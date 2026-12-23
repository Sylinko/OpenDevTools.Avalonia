using System.Text;
using Avalonia.Data.Converters;
using Avalonia.Markup.Xaml.MarkupExtensions;
using OpenDevTools.Avalonia.Services.Changes;

namespace OpenDevTools.Avalonia.Inspection.Properties.ValueSource;

internal abstract record PropertyExpressionRecipe
{
    public abstract PropertyExpressionKind Kind { get; }

    public abstract BindingBase ToBindingBase();

    public abstract string FormatMarkupExtension();

    public virtual XamlSerializedValue SerializeProperty(
        string ownerElementTag,
        string propertyName,
        bool isAttached,
        Type? attachedOwnerType)
    {
        var effectiveName = FormatEffectivePropertyName(propertyName, isAttached, attachedOwnerType);
        var markup = FormatMarkupExtension();
        return new XamlSerializedValue(
            XamlSerializedKind.InlineAttribute,
            $"{effectiveName}=\"{EscapeXmlAttr(markup)}\"");
    }

    internal static string FormatPropertyName(AvaloniaProperty property)
    {
        return property.IsAttached
            ? $"{property.OwnerType.Name}.{property.Name}"
            : property.Name;
    }

    internal static Optional<object?> FromBindingValue(object? raw)
    {
        return ReferenceEquals(raw, AvaloniaProperty.UnsetValue)
            ? default
            : new Optional<object?>(raw);
    }

    internal static string FormatEffectivePropertyName(
        string propertyName,
        bool isAttached,
        Type? attachedOwnerType)
    {
        return isAttached && attachedOwnerType is not null
            ? $"{attachedOwnerType.Name}.{propertyName}"
            : propertyName;
    }

    internal static string EscapeXmlAttr(string text)
    {
        return text
            .Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal)
            .Replace("\"", "&quot;", StringComparison.Ordinal)
            .Replace("\r", "&#xD;", StringComparison.Ordinal)
            .Replace("\n", "&#xA;", StringComparison.Ordinal);
    }

    internal static string FormatMarkupArgument(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return "''";
        }

        var needsQuotes = false;
        foreach (var ch in value)
        {
            if (char.IsWhiteSpace(ch) || ch is ',' or '{' or '}' or '=' or '\'')
            {
                needsQuotes = true;
                break;
            }
        }

        if (!needsQuotes)
        {
            return value;
        }

        var escaped = value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("'", "\\'", StringComparison.Ordinal);
        return $"'{escaped}'";
    }

    internal static string FormatBindingBaseSummary(BindingBase binding)
    {
        return binding switch
        {
            DynamicResourceExtension { ResourceKey: { } dynamicKey } =>
                new DynamicResourceRecipe(dynamicKey).FormatMarkupExtension(),
            TemplateBinding { Property: { } prop } tb =>
                new TemplateBindingRecipe(prop, tb.Mode, tb.Converter, tb.ConverterParameter, tb.ConverterCulture).FormatMarkupExtension(),
            TemplateBinding => "{TemplateBinding}",
            ReflectionBinding rb =>
                new ReflectionBindingRecipe(
                    rb.Path,
                    rb.Mode,
                    rb.UpdateSourceTrigger,
                    rb.StringFormat,
                    FromBindingValue(rb.FallbackValue),
                    FromBindingValue(rb.TargetNullValue),
                    rb.Delay,
                    rb.Converter,
                    rb.ConverterParameter,
                    rb.ConverterCulture,
                    rb.Source,
                    rb.RelativeSource,
                    rb.ElementName).FormatMarkupExtension(),
            CompiledBinding cb => FormatCompiledBindingMarkup(cb),
            MultiBinding mb =>
                new MultiBindingRecipe(
                    mb.Bindings.ToList(),
                    mb.StringFormat,
                    mb.Converter,
                    mb.ConverterParameter,
                    mb.ConverterCulture,
                    FromBindingValue(mb.FallbackValue),
                    FromBindingValue(mb.TargetNullValue),
                    mb.Mode,
                    mb.RelativeSource).FormatMarkupExtension(),
            _ => $"{{{binding.GetType().Name}}}",
        };
    }

    internal static string FormatCompiledBindingMarkup(CompiledBinding binding)
    {
        var path = binding.Path?.ToString() ?? string.Empty;
        var recipe = new ReflectionBindingRecipe(
            path,
            binding.Mode,
            binding.UpdateSourceTrigger,
            binding.StringFormat,
            FromBindingValue(binding.FallbackValue),
            FromBindingValue(binding.TargetNullValue),
            binding.Delay,
            binding.Converter,
            binding.ConverterParameter,
            binding.ConverterCulture,
            binding.Source);
        return recipe.FormatMarkupExtension();
    }

    internal static string FormatFallbackLiteral(object? value)
    {
        return value switch
        {
            null => "{x:Null}",
            string s => FormatMarkupArgument(s),
            bool b => b ? "True" : "False",
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? value.GetType().Name,
        };
    }
}

internal sealed record DynamicResourceRecipe(
    object ResourceKey) : PropertyExpressionRecipe
{
    public override PropertyExpressionKind Kind => PropertyExpressionKind.DynamicResource;

    public override BindingBase ToBindingBase()
    {
        return new DynamicResourceExtension(ResourceKey);
    }

    public override string FormatMarkupExtension()
    {
        if (ResourceKey is Type typeKey)
        {
            return $"{{DynamicResource {{x:Type {PropertyEntry.FormatTypeName(typeKey)}}}}}";
        }

        var keyText = ResourceKey.ToString() ?? string.Empty;
        return $"{{DynamicResource {FormatMarkupArgument(keyText)}}}";
    }
}

internal sealed record TemplateBindingRecipe(
    AvaloniaProperty Property,
    BindingMode Mode = BindingMode.OneWay,
    IValueConverter? Converter = null,
    object? ConverterParameter = null,
    CultureInfo? ConverterCulture = null) : PropertyExpressionRecipe
{
    public override PropertyExpressionKind Kind => PropertyExpressionKind.TemplateBinding;

    public override BindingBase ToBindingBase()
    {
        return new TemplateBinding(Property)
        {
            Mode = Mode,
            Converter = Converter,
            ConverterParameter = ConverterParameter,
            ConverterCulture = ConverterCulture,
        };
    }

    public override string FormatMarkupExtension()
    {
        var propName = FormatPropertyName(Property);
        var parts = new List<string>(2) { propName };
        if (Mode is not (BindingMode.OneWay or BindingMode.Default))
        {
            parts.Add($"Mode={Mode}");
        }

        return $"{{TemplateBinding {string.Join(", ", parts)}}}";
    }
}

internal sealed record ReflectionBindingRecipe(
    string Path,
    BindingMode Mode = BindingMode.Default,
    UpdateSourceTrigger UpdateSourceTrigger = UpdateSourceTrigger.Default,
    string? StringFormat = null,
    Optional<object?> FallbackValue = default,
    Optional<object?> TargetNullValue = default,
    int Delay = 0,
    IValueConverter? Converter = null,
    object? ConverterParameter = null,
    CultureInfo? ConverterCulture = null,
    object? Source = null,
    RelativeSource? RelativeSource = null,
    string? ElementName = null,
    bool WasConvertedFromCompiled = false) : PropertyExpressionRecipe
{
    public override PropertyExpressionKind Kind => PropertyExpressionKind.ReflectionBinding;

    public override BindingBase ToBindingBase()
    {
        var binding = new ReflectionBinding(Path)
        {
            Mode = Mode,
            UpdateSourceTrigger = UpdateSourceTrigger,
            StringFormat = StringFormat,
            Delay = Delay,
            Converter = Converter,
            ConverterParameter = ConverterParameter,
            ConverterCulture = ConverterCulture,
            RelativeSource = RelativeSource,
            ElementName = ElementName,
        };

        if (!ReferenceEquals(Source, AvaloniaProperty.UnsetValue) && Source is not null)
        {
            binding.Source = Source;
        }

        if (FallbackValue.HasValue)
        {
            binding.FallbackValue = FallbackValue.Value;
        }

        if (TargetNullValue.HasValue)
        {
            binding.TargetNullValue = TargetNullValue.Value;
        }

        return binding;
    }

    public override string FormatMarkupExtension()
    {
        var parts = new List<string>();
        if (!string.IsNullOrEmpty(Path))
        {
            parts.Add(Path);
        }

        if (!string.IsNullOrEmpty(ElementName))
        {
            parts.Add($"ElementName={ElementName}");
        }

        if (RelativeSource is not null)
        {
            parts.Add(FormatRelativeSource(RelativeSource));
        }

        if (Mode != BindingMode.Default)
        {
            parts.Add($"Mode={Mode}");
        }

        if (UpdateSourceTrigger != UpdateSourceTrigger.Default)
        {
            parts.Add($"UpdateSourceTrigger={UpdateSourceTrigger}");
        }

        if (Delay > 0)
        {
            parts.Add($"Delay={Delay}");
        }

        if (!string.IsNullOrEmpty(StringFormat))
        {
            parts.Add($"StringFormat={FormatMarkupArgument(StringFormat)}");
        }

        if (FallbackValue.HasValue)
        {
            parts.Add($"FallbackValue={FormatFallbackLiteral(FallbackValue.Value)}");
        }

        if (TargetNullValue.HasValue)
        {
            parts.Add($"TargetNullValue={FormatFallbackLiteral(TargetNullValue.Value)}");
        }

        return parts.Count == 0 ? "{Binding}" : $"{{Binding {string.Join(", ", parts)}}}";
    }

    internal static string FormatRelativeSource(RelativeSource relativeSource)
    {
        if (relativeSource.Mode == RelativeSourceMode.FindAncestor)
        {
            var args = new List<string>(3);
            if (relativeSource.AncestorType is { } ancestorType)
            {
                args.Add($"AncestorType={ancestorType.Name}");
            }

            if (relativeSource.AncestorLevel > 1)
            {
                args.Add($"AncestorLevel={relativeSource.AncestorLevel}");
            }

            if (relativeSource.Tree == TreeType.Logical)
            {
                args.Add("Tree=Logical");
            }

            return args.Count == 0
                ? "RelativeSource={RelativeSource FindAncestor}"
                : $"RelativeSource={{RelativeSource {string.Join(", ", args)}}}";
        }

        return $"RelativeSource={{RelativeSource {relativeSource.Mode}}}";
    }
}

internal sealed record MultiBindingRecipe(
    IReadOnlyList<BindingBase> Bindings,
    string? StringFormat = null,
    IMultiValueConverter? Converter = null,
    object? ConverterParameter = null,
    CultureInfo? ConverterCulture = null,
    Optional<object?> FallbackValue = default,
    Optional<object?> TargetNullValue = default,
    BindingMode Mode = BindingMode.Default,
    RelativeSource? RelativeSource = null) : PropertyExpressionRecipe
{
    public override PropertyExpressionKind Kind => PropertyExpressionKind.MultiBinding;

    public override BindingBase ToBindingBase()
    {
        var multi = new MultiBinding
        {
            StringFormat = StringFormat,
            Converter = Converter,
            ConverterParameter = ConverterParameter,
            ConverterCulture = ConverterCulture,
            Mode = Mode,
            RelativeSource = RelativeSource,
        };

        // Avalonia 12 omits nullable annotations on MultiBinding.FallbackValue/TargetNullValue,
        // though null is valid at runtime for explicit {x:Null}.
#pragma warning disable CS8601
        if (FallbackValue.HasValue)
        {
            multi.FallbackValue = FallbackValue.Value;
        }

        if (TargetNullValue.HasValue)
        {
            multi.TargetNullValue = TargetNullValue.Value;
        }
#pragma warning restore CS8601

        foreach (var child in Bindings)
        {
            multi.Bindings.Add(child);
        }

        return multi;
    }

    public override string FormatMarkupExtension()
    {
        if (!string.IsNullOrEmpty(StringFormat))
        {
            return $"MultiBinding ({Bindings.Count}, StringFormat={FormatMarkupArgument(StringFormat)})";
        }

        return $"MultiBinding ({Bindings.Count})";
    }

    public override XamlSerializedValue SerializeProperty(
        string ownerElementTag,
        string propertyName,
        bool isAttached,
        Type? attachedOwnerType)
    {
        var effectiveName = FormatEffectivePropertyName(propertyName, isAttached, attachedOwnerType);
        var tagName = isAttached && attachedOwnerType is not null
            ? effectiveName
            : $"{ownerElementTag}.{effectiveName}";

        var sb = new StringBuilder();
        sb.Append('<').Append(tagName).AppendLine(">");
        sb.Append("  <MultiBinding");

        if (Mode != BindingMode.Default)
        {
            sb.Append(" Mode=\"").Append(Mode).Append('"');
        }

        if (RelativeSource is not null)
        {
            var relText = ReflectionBindingRecipe.FormatRelativeSource(RelativeSource);
            sb.Append(" RelativeSource=\"").Append(EscapeXmlAttr(relText["RelativeSource=".Length..])).Append('"');
        }

        if (!string.IsNullOrEmpty(StringFormat))
        {
            sb.Append(" StringFormat=\"").Append(EscapeXmlAttr(StringFormat)).Append('"');
        }

        if (FallbackValue.HasValue)
        {
            sb.Append(" FallbackValue=\"").Append(EscapeXmlAttr(FormatFallbackLiteral(FallbackValue.Value))).Append('"');
        }

        if (TargetNullValue.HasValue)
        {
            sb.Append(" TargetNullValue=\"").Append(EscapeXmlAttr(FormatFallbackLiteral(TargetNullValue.Value))).Append('"');
        }

        if (Bindings.Count == 0)
        {
            sb.AppendLine("/>");
        }
        else
        {
            sb.AppendLine(">");
            foreach (var child in Bindings)
            {
                AppendChildBindingElement(sb, child, "    ");
            }

            sb.AppendLine("  </MultiBinding>");
        }

        sb.Append("</").Append(tagName).Append('>');
        return new XamlSerializedValue(XamlSerializedKind.PropertyElement, sb.ToString());
    }

    private static void AppendChildBindingElement(StringBuilder sb, BindingBase child, string indent)
    {
        switch (child)
        {
            case ReflectionBinding rb:
                AppendReflectionBindingElement(
                    sb,
                    rb.Path,
                    rb.Mode,
                    rb.UpdateSourceTrigger,
                    rb.StringFormat,
                    FromBindingValue(rb.FallbackValue),
                    FromBindingValue(rb.TargetNullValue),
                    rb.Delay,
                    rb.ElementName,
                    rb.RelativeSource,
                    indent);
                break;
            case CompiledBinding cb:
                AppendReflectionBindingElement(
                    sb,
                    cb.Path?.ToString(),
                    cb.Mode,
                    cb.UpdateSourceTrigger,
                    cb.StringFormat,
                    FromBindingValue(cb.FallbackValue),
                    FromBindingValue(cb.TargetNullValue),
                    cb.Delay,
                    elementName: null,
                    relativeSource: null,
                    indent);
                break;
            case TemplateBinding { Property: { } prop } tb:
                sb.Append(indent).Append("<TemplateBinding Property=\"").Append(EscapeXmlAttr(FormatPropertyName(prop))).Append('"');
                if (tb.Mode is not (BindingMode.OneWay or BindingMode.Default))
                {
                    sb.Append(" Mode=\"").Append(tb.Mode).Append('"');
                }

                sb.AppendLine("/>");
                break;
            case DynamicResourceExtension { ResourceKey: { } key }:
                var keyAttr = key is Type t ? $"{{x:Type {PropertyEntry.FormatTypeName(t)}}}" : key.ToString() ?? string.Empty;
                sb.Append(indent).Append("<DynamicResource ResourceKey=\"").Append(EscapeXmlAttr(keyAttr)).AppendLine("\"/>");
                break;
            default:
                sb.Append(indent).Append("<!-- ").Append(EscapeXmlAttr(FormatBindingBaseSummary(child))).AppendLine(" -->");
                break;
        }
    }

    private static void AppendReflectionBindingElement(
        StringBuilder sb,
        string? path,
        BindingMode mode,
        UpdateSourceTrigger trigger,
        string? stringFormat,
        Optional<object?> fallbackValue,
        Optional<object?> targetNullValue,
        int delay,
        string? elementName,
        RelativeSource? relativeSource,
        string indent)
    {
        sb.Append(indent).Append("<Binding");
        if (!string.IsNullOrEmpty(path))
        {
            sb.Append(" Path=\"").Append(EscapeXmlAttr(path)).Append('"');
        }

        if (!string.IsNullOrEmpty(elementName))
        {
            sb.Append(" ElementName=\"").Append(EscapeXmlAttr(elementName)).Append('"');
        }

        if (relativeSource is not null)
        {
            var relText = ReflectionBindingRecipe.FormatRelativeSource(relativeSource);
            sb.Append(" RelativeSource=\"").Append(EscapeXmlAttr(relText["RelativeSource=".Length..])).Append('"');
        }

        if (mode != BindingMode.Default)
        {
            sb.Append(" Mode=\"").Append(mode).Append('"');
        }

        if (trigger != UpdateSourceTrigger.Default)
        {
            sb.Append(" UpdateSourceTrigger=\"").Append(trigger).Append('"');
        }

        if (delay > 0)
        {
            sb.Append(" Delay=\"").Append(delay.ToString(CultureInfo.InvariantCulture)).Append('"');
        }

        if (!string.IsNullOrEmpty(stringFormat))
        {
            sb.Append(" StringFormat=\"").Append(EscapeXmlAttr(stringFormat)).Append('"');
        }

        if (fallbackValue.HasValue)
        {
            sb.Append(" FallbackValue=\"").Append(EscapeXmlAttr(FormatFallbackLiteral(fallbackValue.Value))).Append('"');
        }

        if (targetNullValue.HasValue)
        {
            sb.Append(" TargetNullValue=\"").Append(EscapeXmlAttr(FormatFallbackLiteral(targetNullValue.Value))).Append('"');
        }

        sb.AppendLine("/>");
    }
}
