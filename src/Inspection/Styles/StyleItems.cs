using System.Diagnostics.CodeAnalysis;
using Avalonia.Input.Platform;
using Avalonia.Markup.Xaml.MarkupExtensions;
using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Services.SourceMapping;

namespace OpenDevTools.Avalonia.Inspection.Styles;

internal sealed class StyleClassEntry(string name, Action<string> removeAction)
{
    public string Name { get; } = name;

    public string DisplayName => $".{Name}";

    public ICommand RemoveCommand { get; } = new RelayCommand(() => removeAction(name));
}

internal sealed class PseudoClassItem : ObservableObject
{
    private readonly StyledElement _source;
    private readonly IPseudoClasses _pseudoClasses;
    private bool _isUpdating;

    public PseudoClassItem(string name, StyledElement source)
    {
        Name = name;
        _source = source;
        _pseudoClasses = source.Classes;
        SyncFromElement();
    }

    public string Name { get; }

    public bool IsActive
    {
        get;
        set
        {
            if (!SetProperty(ref field, value) || _isUpdating)
            {
                return;
            }

            try
            {
                _pseudoClasses.Set(Name, value);
                Error = null;
            }
            catch (Exception ex)
            {
                Error = ex.Message;
                SyncFromElement();
            }
        }
    }

    public string? Error
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public void SyncFromElement()
    {
        try
        {
            _isUpdating = true;
            IsActive = _source.Classes.Contains(Name);
        }
        finally
        {
            _isUpdating = false;
        }
    }
}

internal class SetterItem : ObservableObject
{
    private readonly Func<IClipboard?>? _clipboardProvider;
    private bool _isActive = true;

    public SetterItem(
        AvaloniaProperty property,
        object? value,
        Func<IClipboard?>? clipboardProvider,
        Action<AvaloniaProperty> navigateToProperty)
    {
        Property = property;
        Name = property.Name;
        RawValue = value;
        ValueText = value?.ToString() ?? "(null)";
        _clipboardProvider = clipboardProvider;

        CopyNameCommand = new RelayCommand(() => CopyText(Name));
        CopyValueCommand = new RelayCommand(CopyValue);
        NavigateToPropertyCommand = new RelayCommand(() => navigateToProperty(Property));
    }

    public AvaloniaProperty Property { get; }

    public string Name { get; }

    public object? RawValue { get; }

    public virtual string ValueText { get; }

    public string DisplayValueText => ValueText.Replace("\r\n", " ↵ ", StringComparison.Ordinal).Replace("\n", " ↵ ", StringComparison.Ordinal);

    public bool IsLongValue => ValueText.Length > 60 || ValueText.Contains('\n');

    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (SetProperty(ref _isActive, value))
            {
                RaisePropertyChanged(nameof(RowOpacity));
            }
        }
    }

    public bool IsVisible
    {
        get;
        set => SetProperty(ref field, value);
    } = true;

    public double RowOpacity => _isActive ? 1.0 : 0.48;

    public ICommand CopyNameCommand { get; }

    public ICommand CopyValueCommand { get; }

    public ICommand NavigateToPropertyCommand { get; }

    protected virtual void CopyValue()
    {
        CopyText(ValueText);
    }

    protected void CopyText(string text)
    {
        if (_clipboardProvider?.Invoke() is { } clipboard && !string.IsNullOrEmpty(text))
        {
            clipboard.SetTextAsync(text).Detach($"Failed to copy '{text}' to clipboard.");
        }
    }
}

internal sealed class BindingSetterItem : SetterItem
{
    public BindingSetterItem(
        AvaloniaProperty property,
        object? value,
        Func<IClipboard?>? clipboardProvider,
        Action<AvaloniaProperty> navigateToProperty)
        : base(property, value, clipboardProvider, navigateToProperty)
    {
        switch (value)
        {
            case Binding binding:
                Path = binding.Path;
                BadgeText = "Bind";
                BadgeIconKind = DevIconKind.Link;
                IsReflectionBinding = true;
                KindTooltip = "Reflection Binding";
                break;
            case CompiledBindingExtension compiledExt:
                Path = compiledExt.Path?.ToString() ?? "(compiled)";
                BadgeText = "Compiled";
                BadgeIconKind = DevIconKind.Link;
                IsCompiledBinding = true;
                KindTooltip = "Compiled Binding";
                break;
            case CompiledBinding compiled:
                Path = compiled.Path?.ToString() ?? "(compiled)";
                BadgeText = "Compiled";
                BadgeIconKind = DevIconKind.Link;
                IsCompiledBinding = true;
                KindTooltip = "Compiled Binding";
                break;
            case TemplateBinding templateBinding:
                Path = templateBinding.Property is { } prop ? $"{prop.OwnerType.Name}.{prop.Name}" : "Unassigned";
                BadgeText = "Template";
                BadgeIconKind = DevIconKind.Layers;
                IsTemplateBinding = true;
                KindTooltip = "Template Binding";
                break;
            default:
                Path = value?.ToString() ?? "(binding)";
                BadgeText = "Bind";
                BadgeIconKind = DevIconKind.Link;
                IsReflectionBinding = true;
                KindTooltip = "Binding";
                break;
        }
    }

    public string Path { get; }

    public string BadgeText { get; }

    public DevIconKind BadgeIconKind { get; }

    public bool IsReflectionBinding { get; }

    public bool IsCompiledBinding { get; }

    public bool IsTemplateBinding { get; }

    public string KindTooltip { get; }

    protected override void CopyValue()
    {
        CopyText(Path);
    }
}

internal sealed class ResourceSetterItem : SetterItem
{
    public ResourceSetterItem(
        AvaloniaProperty property,
        object resourceKey,
        object? resolvedValue,
        bool isDynamic,
        Func<IClipboard?>? clipboardProvider,
        Action<AvaloniaProperty> navigateToProperty,
        Action<object>? revealResource = null)
        : base(property, resolvedValue, clipboardProvider, navigateToProperty)
    {
        ResourceKey = resourceKey;
        ResourceKeyText = resourceKey.ToString() ?? "(key)";
        IsDynamicResource = isDynamic;
        BadgeText = isDynamic ? "DynRes" : "StaticRes";
        BadgeIconKind = DevIconKind.Diamond;
        KindTooltip = isDynamic ? "DynamicResource" : "StaticResource";
        CanRevealResource = revealResource is not null;
        CopyResourceKeyCommand = new RelayCommand(() => CopyText(ResourceKeyText));
        RevealResourceCommand = new RelayCommand(
            () => revealResource?.Invoke(ResourceKey),
            () => CanRevealResource);
    }

    public object ResourceKey { get; }

    public string ResourceKeyText { get; }

    public bool IsDynamicResource { get; }

    public string BadgeText { get; }

    public DevIconKind BadgeIconKind { get; }

    public string KindTooltip { get; }

    public bool CanRevealResource { get; }

    public ICommand CopyResourceKeyCommand { get; }

    public RelayCommand RevealResourceCommand { get; }
}

internal sealed class ValueFrameItem : ObservableObject
{
    private bool _isActive;

    public ValueFrameItem(
        StyledElement element,
        IValueFrameDiagnostic frame,
        Func<IClipboard?>? clipboardProvider,
        Action<AvaloniaProperty> navigateToProperty,
        ISourceLocator? sourceLocator = null,
        ISourceNavigationService? sourceNavigator = null,
        Action<object>? revealResource = null)
    {
        Frame = frame;
        Description = BuildDescription(frame);
        IsActive = frame.IsActive;

        SourceLocation = frame.Source is not null && sourceLocator is not null
            ? sourceLocator.Locate(frame.Source)
            : null;
        SourceDisplayText = SourceLocation?.DisplayText;
        CanOpenSource = SourceLocation is { } location && sourceNavigator?.CanOpen(location) is true;
        SourceToolTip = SourceLocation is { } loc
            ? (CanOpenSource && sourceNavigator is not null ? sourceNavigator.GetOpenActionLabel(loc) : loc.FilePath ?? loc.DisplayText)
            : null;
        OpenSourceCommand = new RelayCommand(
            () =>
            {
                if (SourceLocation is { } openLoc && sourceNavigator is not null)
                {
                    sourceNavigator.Open(openLoc);
                }
            },
            () => CanOpenSource);

        var setters = new List<SetterItem>();
        foreach (var (property, value) in frame.Values)
        {
            if (TryGetResourceInfo(value, out var key, out var isDynamic))
            {
                object? resolved;
                try
                {
                    resolved = element.FindResource(key);
                }
                catch
                {
                    resolved = AvaloniaProperty.UnsetValue;
                }

                var displayValue = ReferenceEquals(resolved, AvaloniaProperty.UnsetValue) ? "(unresolved)" : resolved;
                setters.Add(new ResourceSetterItem(property, key, displayValue, isDynamic, clipboardProvider, navigateToProperty, revealResource));
            }
            else if (value is BindingBase)
            {
                setters.Add(new BindingSetterItem(property, value, clipboardProvider, navigateToProperty));
            }
            else
            {
                setters.Add(new SetterItem(property, value, clipboardProvider, navigateToProperty));
            }
        }

        Setters = setters;
    }

    public IValueFrameDiagnostic Frame { get; }

    public string Description { get; }

    public SourceLocation? SourceLocation { get; }

    public string? SourceDisplayText { get; }

    public bool HasSource => !string.IsNullOrEmpty(SourceDisplayText);

    public bool CanOpenSource { get; }

    public string? SourceToolTip { get; }

    public RelayCommand OpenSourceCommand { get; }

    public IReadOnlyList<SetterItem> Setters { get; }

    public bool IsActive
    {
        get => _isActive;
        private set
        {
            if (SetProperty(ref _isActive, value))
            {
                RaisePropertyChanged(nameof(HeaderOpacity));
            }
        }
    }

    public bool IsVisible
    {
        get;
        set => SetProperty(ref field, value);
    } = true;

    public double HeaderOpacity => _isActive ? 1.0 : 0.55;

    public void SyncIsActive()
    {
        IsActive = Frame.IsActive;
    }

    private static bool TryGetResourceInfo(object? value, [NotNullWhen(true)] out object? key, out bool isDynamic)
    {
        switch (value)
        {
            case StaticResourceExtension { ResourceKey: { } staticKey }:
                key = staticKey;
                isDynamic = false;
                return true;
            case DynamicResourceExtension { ResourceKey: { } dynamicKey }:
                key = dynamicKey;
                isDynamic = true;
                return true;
            default:
                key = null;
                isDynamic = false;
                return false;
        }
    }

    private static string BuildDescription(IValueFrameDiagnostic frame)
    {
        var sourceText = SourceToString(frame.Source);
        return (frame.Type, sourceText) switch
        {
            (IValueFrameDiagnostic.FrameType.Local, _) => $"Local Values {sourceText}".TrimEnd(),
            (IValueFrameDiagnostic.FrameType.Template, _) => $"Template {sourceText}".TrimEnd(),
            (IValueFrameDiagnostic.FrameType.Theme, _) => $"Theme {sourceText}".TrimEnd(),
            (_, { Length: > 0 }) => sourceText,
            _ => frame.Priority.ToString(),
        };
    }

    private static string? SourceToString(object? source)
    {
        switch (source)
        {
            case Style style:
            {
                StyleBase? current = style;
                var selectors = new Stack<string>();
                while (current is not null)
                {
                    switch (current)
                    {
                        case Style { Selector: { } selector }:
                            selectors.Push(selector.ToString());
                            break;
                        case ControlTheme theme:
                            selectors.Push("Theme " + theme.TargetType?.Name);
                            break;
                    }

                    current = current.Parent as StyleBase;
                }

                return string.Concat(selectors).Replace("^", string.Empty);
            }
            case ControlTheme controlTheme:
                return controlTheme.TargetType?.Name;
            default:
                return source?.ToString();
        }
    }
}