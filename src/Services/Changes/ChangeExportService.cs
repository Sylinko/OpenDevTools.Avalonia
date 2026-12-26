using System.Reflection;
using System.Text;
using OpenDevTools.Avalonia.Inspection.Properties;
using OpenDevTools.Avalonia.Services.AiExport;
using OpenDevTools.Avalonia.Services.SourceMapping;

namespace OpenDevTools.Avalonia.Services.Changes;

internal sealed record ChangeConflictGroup(
    SourceLocation SourceLocation,
    string PropertyDisplayName,
    IReadOnlyList<ChangeEntry> ConflictingEntries);

internal sealed record ChangePromptOptions(
    string? UserNote = null,
    bool IncludeTreePath = true,
    bool IncludeSourceSnippet = true,
    bool IncludeOriginDetails = true);

internal sealed class ChangeExportService(IXamlValueSerializer serializer, SourceSnippetReader snippetReader)
{
    private readonly IXamlValueSerializer _serializer = serializer ?? throw new ArgumentNullException(nameof(serializer));
    private readonly SourceSnippetReader _snippetReader = snippetReader ?? throw new ArgumentNullException(nameof(snippetReader));

    public IReadOnlyDictionary<Guid, ChangeConflictGroup> DetectConflicts(IReadOnlyList<ChangeEntry> entries)
    {
        var result = new Dictionary<Guid, ChangeConflictGroup>();
        if (entries.Count < 2)
        {
            return result;
        }

        var buckets = new Dictionary<ConflictBucketKey, List<ChangeEntry>>();
        foreach (var entry in entries)
        {
            if (entry.SourceLocation is not { } location)
            {
                continue;
            }

            var key = new ConflictBucketKey(
                GetLocationKey(location),
                location.LineNumber,
                location.LinePosition,
                entry.IsStyleClassChange
                    ? $"Classes:{entry.PropertyName}"
                    : GetRelativePropertyKey(entry));

            if (!buckets.TryGetValue(key, out var list))
            {
                list = [];
                buckets[key] = list;
            }

            list.Add(entry);
        }

        foreach (var list in buckets.Values)
        {
            if (list.Count < 2 || !HasDistinctTargets(list))
            {
                continue;
            }

            var signatures = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in list)
            {
                signatures.Add(GetValueSignature(entry));
            }

            if (signatures.Count < 2)
            {
                continue;
            }

            var first = list[0];
            var location = first.SourceLocation;
            if (location is null)
            {
                continue;
            }

            var propName = first.IsStyleClassChange
                ? $"{first.RootElementTypeName}.Classes (.{first.PropertyName})"
                : $"{first.RootElementTypeName}.{GetRelativePropertyKey(first)}";
            var group = new ChangeConflictGroup(location, propName, [.. list]);

            foreach (var entry in list)
            {
                result[entry.Id] = group;
            }
        }

        return result;
    }

    public XamlSerializedValue SerializeEntry(ChangeEntry entry)
    {
        if (entry.IsStyleClassChange)
        {
            return entry.CurrentClassPresent
                ? new XamlSerializedValue(XamlSerializedKind.InlineAttribute, $"Classes=\"{entry.PropertyName}\"")
                : new XamlSerializedValue(
                    XamlSerializedKind.InlineAttribute,
                    $"<!-- Remove class '.{entry.PropertyName}' from Classes -->");
        }

        var effectiveName = GetEffectivePropertyName(entry);
        if (entry.IsCleared)
        {
            return new XamlSerializedValue(
                XamlSerializedKind.InlineAttribute,
                $"<!-- Clear/remove {effectiveName} -->");
        }

        if (entry.IsResourceDictionaryTarget && entry.DictionaryKey is { } dictKey)
        {
            if (entry.LastMutationKind == PropertyMutationKind.DictionaryRemove)
            {
                return new XamlSerializedValue(
                    XamlSerializedKind.InlineAttribute,
                    $"<!-- Remove resource {FormatResourceKeyAttribute(dictKey)} -->");
            }

            return SerializeResourceEntry(dictKey, entry.CurrentValue);
        }

        if (entry.CurrentExpression is { } currentExpr)
        {
            return currentExpr.Recipe is { } recipe
                ? recipe.SerializeProperty(
                    entry.RootElementTypeName,
                    GetUnprefixedPropertyName(entry),
                    entry.IsAttached,
                    entry.AvaloniaProperty?.OwnerType)
                : new XamlSerializedValue(
                    XamlSerializedKind.InlineAttribute,
                    $"{effectiveName}=\"{currentExpr.XamlText}\"");
        }

        if (entry.IsSubObjectChange)
        {
            if (TryResolveRootProperty(entry, out var rootPropName, out var rootPropValue, out var rootDeclaredType, out var rootIsAttached, out var rootAttachedOwner))
            {
                return _serializer.SerializeProperty(
                    entry.RootElementTypeName,
                    rootPropName,
                    rootPropValue,
                    rootDeclaredType,
                    rootIsAttached,
                    rootAttachedOwner);
            }

            return _serializer.SerializeProperty(
                StripElementName(entry.TargetDescription),
                GetUnprefixedPropertyName(entry),
                entry.CurrentValue,
                GetDeclaredType(entry),
                entry.IsAttached,
                entry.AvaloniaProperty?.OwnerType);
        }

        var unprefixedName = GetUnprefixedPropertyName(entry);
        return _serializer.SerializeProperty(
            entry.RootElementTypeName,
            unprefixedName,
            entry.CurrentValue,
            GetDeclaredType(entry),
            entry.IsAttached,
            entry.AvaloniaProperty?.OwnerType);
    }

    private XamlSerializedValue SerializeResourceEntry(object key, object? value)
    {
        var keyAttr = FormatResourceKeyAttribute(key);
        switch (value)
        {
            case null:
                return new XamlSerializedValue(XamlSerializedKind.PropertyElement, $"<x:Null {keyAttr}/>");
            case ISolidColorBrush solid:
            {
                var colorText = DefaultXamlValueSerializer.FormatColor(solid.Color);
                var opacityAttr = Math.Abs(solid.Opacity - 1.0) >= 0.0005
                    ? $" Opacity=\"{DefaultXamlValueSerializer.FormatDouble(solid.Opacity)}\""
                    : string.Empty;
                return new XamlSerializedValue(
                    XamlSerializedKind.PropertyElement,
                    $"<SolidColorBrush {keyAttr} Color=\"{colorText}\"{opacityAttr}/>");
            }
            case Color color:
                return new XamlSerializedValue(
                    XamlSerializedKind.PropertyElement,
                    $"<Color {keyAttr}>{DefaultXamlValueSerializer.FormatColor(color)}</Color>");
        }

        var serialized = _serializer.SerializeValue(value, value.GetType());
        if (!serialized.IsSupported)
        {
            return serialized;
        }

        if (serialized.Kind == XamlSerializedKind.PropertyElement)
        {
            var trimmed = serialized.Text.TrimStart();
            if (trimmed.StartsWith('<'))
            {
                var tagEnd = 1;
                while (tagEnd < trimmed.Length &&
                       !char.IsWhiteSpace(trimmed[tagEnd]) &&
                       trimmed[tagEnd] is not ('>' or '/'))
                {
                    tagEnd++;
                }

                return new XamlSerializedValue(
                    XamlSerializedKind.PropertyElement,
                    $"{trimmed[..tagEnd]} {keyAttr}{trimmed[tagEnd..]}");
            }

            return serialized;
        }

        var tag = MapResourceElementTag(value.GetType());
        return new XamlSerializedValue(
            XamlSerializedKind.PropertyElement,
            $"<{tag} {keyAttr}>{serialized.Text}</{tag}>");
    }

    private static string FormatResourceKeyAttribute(object key)
    {
        if (key is Type keyType)
        {
            return $"x:Key=\"{{x:Type {DefaultXamlValueSerializer.EscapeXmlAttr(keyType.Name)}}}\"";
        }

        return $"x:Key=\"{DefaultXamlValueSerializer.EscapeXmlAttr(key.ToString() ?? string.Empty)}\"";
    }

    private static string MapResourceElementTag(Type type)
    {
        if (type == typeof(string))
        {
            return "x:String";
        }

        if (type == typeof(double))
        {
            return "x:Double";
        }

        if (type == typeof(float))
        {
            return "x:Single";
        }

        if (type == typeof(int))
        {
            return "x:Int32";
        }

        if (type == typeof(long))
        {
            return "x:Int64";
        }

        if (type == typeof(bool))
        {
            return "x:Boolean";
        }

        if (type == typeof(decimal))
        {
            return "x:Decimal";
        }

        return type.Name;
    }

    private static string StripElementName(string description)
    {
        var hashIndex = description.IndexOf('#');
        return hashIndex > 0 ? description[..hashIndex] : description;
    }

    public string FormatEntryXaml(ChangeEntry entry)
    {
        var serialized = SerializeEntry(entry);
        return serialized.IsSupported
            ? serialized.Text
            : $"<!-- {GetEffectivePropertyName(entry)}: {entry.NewValueSummary} ({serialized.Reason}) -->";
    }

    public SourceAttributePeek? PeekSourceAttribute(ChangeEntry entry)
    {
        if (entry.SourceLocation is not { IsLocalFile: true } location ||
            entry.IsStyleClassChange ||
            entry.IsSubObjectChange ||
            entry.IsResourceDictionaryTarget)
        {
            return null;
        }

        var snippet = _snippetReader.ReadSnippet(location, contextLines: 0);
        return snippet?.TargetStartTagText is { } startTag
            ? _snippetReader.PeekAttribute(startTag, GetEffectivePropertyName(entry))
            : null;
    }

    public string ExportXamlSnippets(IReadOnlyList<ChangeEntry> entries)
    {
        if (entries.Count == 0)
        {
            return string.Empty;
        }

        var groups = GroupByRootElement(entries);
        var builder = new StringBuilder();

        for (var g = 0; g < groups.Count; g++)
        {
            if (g > 0)
            {
                builder.AppendLine();
                builder.AppendLine();
            }

            var group = groups[g];
            var representative = group.Entries[0];
            builder.Append("<!-- ");
            builder.Append(representative.RootElementDescription);
            builder.Append(" — ");
            builder.Append(FormatHeaderSourceLabel(representative));
            builder.AppendLine(" -->");

            AppendClassesSnippet(builder, group.Entries);

            var emittedRootSubProps = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in group.Entries)
            {
                if (entry.IsStyleClassChange)
                {
                    continue;
                }

                if (entry.IsSubObjectChange)
                {
                    var rootPropKey = GetTopLevelSubObjectPropertyName(entry);
                    if (rootPropKey is not null && !emittedRootSubProps.Add(rootPropKey))
                    {
                        continue;
                    }
                }

                builder.AppendLine(FormatEntryXaml(entry));
            }
        }

        return builder.ToString().TrimEnd();
    }

    public string ExportAiPrompt(
        IReadOnlyList<ChangeEntry> entries,
        ChangePromptOptions? options = null,
        SensitiveDataRedactor? redactor = null)
    {
        if (entries.Count == 0)
        {
            return string.Empty;
        }

        var opts = options ?? new ChangePromptOptions();
        var builder = new StringBuilder();
        builder.AppendLine("The following temporary runtime UI changes were recorded in Avalonia DevTools during inspection:");

        if (!string.IsNullOrWhiteSpace(opts.UserNote))
        {
            builder.AppendLine();
            builder.Append("> Note: ");
            builder.AppendLine(opts.UserNote.Trim());
        }

        var groups = GroupByRootElement(entries);
        for (var g = 0; g < groups.Count; g++)
        {
            var group = groups[g];
            var representative = group.Entries[0];
            var context = representative.Context;

            builder.AppendLine();
            builder.Append("## ");
            builder.Append(g + 1);
            builder.Append(". `");
            builder.Append(representative.RootElementDescription);
            builder.Append("` — ");
            if (representative.SourceLocation is { } directSource)
            {
                builder.Append('`');
                builder.Append(FormatLocationPath(directSource));
                builder.Append('`');
            }
            else
            {
                builder.Append("*(no direct XAML source)*");
            }

            builder.AppendLine();

            if (opts.IncludeTreePath && !string.IsNullOrEmpty(context.ElementTreePath))
            {
                builder.Append("- **Tree path**: `");
                builder.Append(context.ElementTreePath);
                builder.AppendLine("`");
            }

            if (representative.SourceLocation is null && context.NearestAncestorSource is { } ancestorSource)
            {
                builder.Append("- **Nearest ancestor with source**: ");
                if (!string.IsNullOrEmpty(context.NearestAncestorDescription))
                {
                    builder.Append('`');
                    builder.Append(context.NearestAncestorDescription);
                    builder.Append("` at ");
                }

                builder.Append('`');
                builder.Append(FormatLocationPath(ancestorSource));
                builder.AppendLine("`");
            }

            if (context.ElementClasses.Count > 0)
            {
                builder.Append("- **Classes**: ");
                builder.AppendLine(string.Join(", ", context.ElementClasses.Select(static c => $"`.{c}`")));
            }

            if (!string.IsNullOrEmpty(context.DataContextTypeName))
            {
                builder.Append("- **DataContext**: `");
                builder.Append(context.DataContextTypeName);
                builder.AppendLine("`");
            }

            SourceSnippet? snippet = null;
            if (opts.IncludeSourceSnippet && representative.SourceLocation is { IsLocalFile: true } localSource)
            {
                snippet = _snippetReader.ReadSnippet(localSource, contextLines: 0);
                if (!string.IsNullOrEmpty(snippet?.TargetStartTagText))
                {
                    builder.Append("- **Current source** (`");
                    builder.Append(localSource.DisplayText);
                    builder.AppendLine("`):");
                    builder.AppendLine("  ```xml");
                    AppendIndentedBlock(builder, snippet.TargetStartTagText, "  ");
                    builder.AppendLine("  ```");
                }
            }

            builder.AppendLine("- **Changes**:");
            AppendClassChangeBullets(builder, group.Entries);

            foreach (var entry in group.Entries)
            {
                if (entry.IsStyleClassChange)
                {
                    continue;
                }

                var displayProp = entry.IsSubObjectChange
                    ? GetRelativePropertyKey(entry)
                    : GetEffectivePropertyName(entry);

                var isSensitiveChange = IsSensitiveChangeEntry(entry, redactor, out var sensitiveCategory);
                var oldSummary = isSensitiveChange && redactor is not null
                    ? redactor.RedactValue(sensitiveCategory, entry.OldValueSummary, isUserText: true)
                    : entry.OldValueSummary;
                var newSummary = isSensitiveChange && redactor is not null && !entry.IsCleared
                    ? redactor.RedactValue(sensitiveCategory, entry.NewValueSummary, isUserText: true)
                    : entry.NewValueSummary;

                builder.Append("  - `");
                builder.Append(displayProp);
                builder.Append("`: `");
                builder.Append(oldSummary);
                builder.Append("` -> `");
                builder.Append(newSummary);
                builder.Append('`');

                if (opts.IncludeOriginDetails)
                {
                    AppendOriginAnnotation(builder, entry);
                }

                if (entry.IsResourceDictionaryTarget)
                {
                    builder.Append(" *(resource in `");
                    builder.Append(!string.IsNullOrEmpty(entry.ResourceOwnerLabel) ? entry.ResourceOwnerLabel : entry.TargetDescription);
                    builder.Append('`');
                    if (entry.ResourceThemeVariant is { } themeVariant)
                    {
                        builder.Append(", ThemeVariant: `");
                        builder.Append(themeVariant);
                        builder.Append('`');
                    }

                    if (!entry.OriginallyHadDictionaryKey)
                    {
                        builder.Append(", new local override");
                    }

                    builder.Append(")*");
                }

                if (entry is { OriginalExpression: { } origExpr, CurrentExpression: null })
                {
                    switch (entry.LastMutationKind)
                    {
                        case PropertyMutationKind.DetachExpression:
                            builder.Append(" *(detached ");
                            builder.Append(origExpr.Kind);
                            builder.Append(")*");
                            break;
                        case PropertyMutationKind.SetValue when !entry.WasOriginalExpressionDetached:
                            builder.Append(" *(local override over ");
                            builder.Append(origExpr.Kind);
                            builder.Append(")*");
                            break;
                    }
                }

                if (entry.CurrentExpression is null && snippet?.TargetStartTagText is { } startTag && !entry.IsSubObjectChange)
                {
                    var peek = _snippetReader.PeekAttribute(startTag, GetEffectivePropertyName(entry));
                    if (peek is { IsMarkupExtension: true })
                    {
                        builder.Append(" *(source currently uses `");
                        builder.Append(peek.RawValue);
                        builder.Append("`)*");
                    }
                }

                builder.AppendLine();

                if (!entry.IsCleared)
                {
                    if (isSensitiveChange && redactor is not null)
                    {
                        builder.Append("    - XAML: `");
                        builder.Append(GetEffectivePropertyName(entry));
                        builder.Append("=\"");
                        builder.Append(newSummary);
                        builder.AppendLine("\"`");
                    }
                    else
                    {
                        var serialized = SerializeEntry(entry);
                        if (serialized.IsSupported)
                        {
                            if (serialized.Kind == XamlSerializedKind.PropertyElement)
                            {
                                builder.AppendLine("    ```xml");
                                AppendIndentedBlock(builder, serialized.Text, "    ");
                                builder.AppendLine("    ```");
                            }
                            else
                            {
                                builder.Append("    - XAML: `");
                                builder.Append(serialized.Text);
                                builder.AppendLine("`");
                            }
                        }
                        else if (!string.IsNullOrEmpty(serialized.Reason))
                        {
                            builder.Append("    - *(");
                            builder.Append(serialized.Reason);
                            builder.AppendLine(")*");
                        }
                    }
                }
            }
        }

        var conflicts = DetectConflicts(entries);
        if (conflicts.Count > 0)
        {
            var uniqueGroups = new List<ChangeConflictGroup>();
            var seen = new HashSet<ChangeConflictGroup>(ReferenceEqualityComparer.Instance);
            foreach (var conflict in conflicts.Values)
            {
                if (seen.Add(conflict))
                {
                    uniqueGroups.Add(conflict);
                }
            }

            builder.AppendLine();
            builder.AppendLine("## Potential Conflicts");
            foreach (var conflict in uniqueGroups)
            {
                builder.Append("- `");
                builder.Append(FormatLocationPath(conflict.SourceLocation));
                builder.Append("` — `");
                builder.Append(conflict.PropertyDisplayName);
                builder.AppendLine("`:");

                for (var i = 0; i < conflict.ConflictingEntries.Count; i++)
                {
                    var entry = conflict.ConflictingEntries[i];
                    builder.Append("  - Instance ");
                    builder.Append(i + 1);
                    if (!string.IsNullOrEmpty(entry.Context.DataContextTypeName))
                    {
                        builder.Append(" (`");
                        builder.Append(entry.Context.DataContextTypeName);
                        builder.Append("`)");
                    }
                    else if (!string.Equals(entry.RootElementDescription, entry.RootElementTypeName, StringComparison.Ordinal))
                    {
                        builder.Append(" (`");
                        builder.Append(entry.RootElementDescription);
                        builder.Append("`)");
                    }

                    var conflictSensitive = IsSensitiveChangeEntry(entry, redactor, out var conflictCategory);
                    var conflictOld = conflictSensitive && redactor is not null
                        ? redactor.RedactValue(conflictCategory, entry.OldValueSummary, isUserText: true)
                        : entry.OldValueSummary;
                    var conflictNew = conflictSensitive && redactor is not null && !entry.IsCleared
                        ? redactor.RedactValue(conflictCategory, entry.NewValueSummary, isUserText: true)
                        : entry.NewValueSummary;

                    builder.Append(": `");
                    builder.Append(conflictOld);
                    builder.Append("` -> `");
                    builder.Append(conflictNew);
                    builder.AppendLine("`");
                }
            }
        }

        return builder.ToString().TrimEnd();
    }

    private static bool IsSensitiveChangeEntry(
        ChangeEntry entry,
        SensitiveDataRedactor? redactor,
        out string sensitiveCategory)
    {
        sensitiveCategory = "secret";
        if (redactor is null || redactor.Mode == AiRedactionMode.Off || entry.IsStyleClassChange)
        {
            return false;
        }

        if (entry.TargetRef.TryGetTarget(out var target))
        {
            if (SensitiveDataRedactor.IsSensitiveControlTextProperty(target, entry.AvaloniaProperty, entry.PropertyName))
            {
                sensitiveCategory = "password";
                return true;
            }

            var member = (MemberInfo?)entry.ClrProperty ?? entry.ClrField;
            if (SensitiveDataRedactor.IsSensitiveMember(member, entry.CurrentValue) ||
                SensitiveDataRedactor.IsSensitiveMember(member, entry.OriginalValue))
            {
                sensitiveCategory = "password";
                return true;
            }
        }

        if (redactor.IsSensitiveKey(entry.PropertyName))
        {
            sensitiveCategory = entry.PropertyName.Contains("pass", StringComparison.OrdinalIgnoreCase) ? "password" : "secret";
            return true;
        }

        return false;
    }

    private static void AppendClassesSnippet(StringBuilder builder, IReadOnlyList<ChangeEntry> entries)
    {
        var added = new List<string>();
        var removed = new List<string>();
        ChangeEntry? sample = null;

        foreach (var entry in entries)
        {
            if (!entry.IsStyleClassChange)
            {
                continue;
            }

            sample ??= entry;
            if (entry.CurrentClassPresent)
            {
                added.Add(entry.PropertyName);
            }
            else
            {
                removed.Add(entry.PropertyName);
            }
        }

        if (sample is null)
        {
            return;
        }

        var deltaParts = new List<string>();
        foreach (var name in added)
        {
            deltaParts.Add($"+{name}");
        }

        foreach (var name in removed)
        {
            deltaParts.Add($"-{name}");
        }

        builder.Append("<!-- Classes: ");
        builder.Append(string.Join(", ", deltaParts));
        builder.AppendLine(" -->");

        var effectiveClasses = new List<string>();
        if (sample.RootTargetRef.TryGetTarget(out var rootObj) && rootObj is StyledElement styledRoot)
        {
            foreach (var className in styledRoot.Classes)
            {
                if (!className.StartsWith(':'))
                {
                    effectiveClasses.Add(className);
                }
            }
        }
        else
        {
            var set = new List<string>(sample.Context.ElementClasses);
            foreach (var name in removed)
            {
                set.Remove(name);
            }

            foreach (var name in added)
            {
                if (!set.Contains(name))
                {
                    set.Add(name);
                }
            }

            effectiveClasses.AddRange(set);
        }

        if (effectiveClasses.Count > 0)
        {
            builder.Append("Classes=\"");
            builder.Append(string.Join(' ', effectiveClasses));
            builder.AppendLine("\"");
        }
    }

    private static void AppendClassChangeBullets(StringBuilder builder, IReadOnlyList<ChangeEntry> entries)
    {
        var added = new List<string>();
        var removed = new List<string>();

        foreach (var entry in entries)
        {
            if (!entry.IsStyleClassChange)
            {
                continue;
            }

            if (entry.CurrentClassPresent)
            {
                added.Add($"`.{entry.PropertyName}`");
            }
            else
            {
                removed.Add($"`.{entry.PropertyName}`");
            }
        }

        if (added.Count == 0 && removed.Count == 0)
        {
            return;
        }

        var parts = new List<string>();
        if (added.Count > 0)
        {
            parts.Add($"added {string.Join(", ", added)}");
        }

        if (removed.Count > 0)
        {
            parts.Add($"removed {string.Join(", ", removed)}");
        }

        builder.Append("  - `Classes`: ");
        builder.AppendLine(string.Join("; ", parts));
    }

    private static void AppendOriginAnnotation(StringBuilder builder, ChangeEntry entry)
    {
        if (entry.Context.StyleProvenance is { } provenance)
        {
            builder.Append(" *(origin: Style `");
            builder.Append(provenance.SelectorDescription);
            builder.Append('`');
            if (provenance.SourceLocation is { } styleLocation)
            {
                builder.Append(" at ");
                builder.Append(styleLocation.DisplayText);
            }

            if (!string.IsNullOrEmpty(provenance.OriginalExpression))
            {
                builder.Append(", expression: `");
                builder.Append(provenance.OriginalExpression);
                builder.Append('`');
            }

            builder.Append(")*");
            return;
        }

        if (entry.OriginalPriority is { } priority)
        {
            builder.Append(" *(origin: ");
            builder.Append(priority);
            builder.Append(")*");
        }
    }

    private static void AppendIndentedBlock(StringBuilder builder, string text, string indent)
    {
        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        var lines = normalized.Split('\n');
        foreach (var line in lines)
        {
            builder.Append(indent);
            builder.AppendLine(line);
        }
    }

    private static List<ElementChangeGroup> GroupByRootElement(IReadOnlyList<ChangeEntry> entries)
    {
        var groups = new List<ElementChangeGroup>();
        var aliveMap = new Dictionary<object, ElementChangeGroup>(ReferenceEqualityComparer.Instance);
        var deadMap = new Dictionary<DeadElementKey, ElementChangeGroup>();

        foreach (var entry in entries)
        {
            ElementChangeGroup? group;
            if (entry.RootTargetRef.TryGetTarget(out var rootTarget))
            {
                if (!aliveMap.TryGetValue(rootTarget, out group))
                {
                    group = new ElementChangeGroup([]);
                    aliveMap[rootTarget] = group;
                    groups.Add(group);
                }
            }
            else
            {
                var loc = entry.SourceLocation;
                var deadKey = new DeadElementKey(
                    entry.RootElementDescription,
                    loc is not null ? GetLocationKey(loc) : string.Empty,
                    loc?.LineNumber ?? 0,
                    loc?.LinePosition ?? 0);
                if (!deadMap.TryGetValue(deadKey, out group))
                {
                    group = new ElementChangeGroup([]);
                    deadMap[deadKey] = group;
                    groups.Add(group);
                }
            }

            group.Entries.Add(entry);
        }

        return groups;
    }

    private static bool HasDistinctTargets(List<ChangeEntry> list)
    {
        for (var i = 0; i < list.Count; i++)
        {
            var leftAlive = list[i].TargetRef.TryGetTarget(out var leftTarget);
            for (var j = i + 1; j < list.Count; j++)
            {
                var rightAlive = list[j].TargetRef.TryGetTarget(out var rightTarget);
                if (!leftAlive || !rightAlive || !ReferenceEquals(leftTarget, rightTarget))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private string GetValueSignature(ChangeEntry entry)
    {
        if (entry.IsStyleClassChange)
        {
            return entry.CurrentClassPresent ? "class:present" : "class:absent";
        }

        if (entry.IsCleared)
        {
            return "<cleared>";
        }

        if (entry.CurrentExpression is { } currentExpr)
        {
            return $"expr:{currentExpr.Kind}:{currentExpr.XamlText}";
        }

        var serialized = _serializer.SerializeValue(entry.CurrentValue, GetDeclaredType(entry));
        if (serialized.IsSupported)
        {
            return $"{serialized.Kind}:{serialized.Text}";
        }

        return entry.CurrentValue?.ToString() ?? "(null)";
    }

    private static bool TryResolveRootProperty(
        ChangeEntry entry,
        out string propName,
        out object? propValue,
        out Type? declaredType,
        out bool isAttached,
        out Type? attachedOwnerType)
    {
        propName = string.Empty;
        propValue = null;
        declaredType = null;
        isAttached = false;
        attachedOwnerType = null;

        if (!entry.RootTargetRef.TryGetTarget(out var rootObj))
        {
            return false;
        }

        var topSegment = GetTopLevelSubObjectPropertyName(entry);
        if (string.IsNullOrEmpty(topSegment))
        {
            return false;
        }

        if (rootObj is AvaloniaObject avaloniaObj)
        {
            var registered = AvaloniaPropertyRegistry.Instance.GetRegistered(avaloniaObj);
            foreach (var ap in registered)
            {
                if (string.Equals(ap.Name, topSegment, StringComparison.Ordinal))
                {
                    propName = ap.Name;
                    propValue = avaloniaObj.GetValue(ap);
                    declaredType = ap.PropertyType;
                    isAttached = ap.IsAttached;
                    attachedOwnerType = ap.OwnerType;
                    return true;
                }
            }
        }

        var clrProp = rootObj.GetType().GetProperty(topSegment, BindingFlags.Public | BindingFlags.Instance);
        if (clrProp is { CanRead: true } && clrProp.GetIndexParameters().Length == 0)
        {
            propName = clrProp.Name;
            propValue = clrProp.GetValue(rootObj);
            declaredType = clrProp.PropertyType;
            return true;
        }

        return false;
    }

    private static string? GetTopLevelSubObjectPropertyName(ChangeEntry entry)
    {
        var relative = GetRelativePropertyKey(entry);
        if (string.IsNullOrEmpty(relative))
        {
            return null;
        }

        var dotIndex = relative.IndexOf('.');
        var bracketIndex = relative.IndexOf('[');
        var end = relative.Length;
        if (dotIndex > 0 && dotIndex < end)
        {
            end = dotIndex;
        }

        if (bracketIndex > 0 && bracketIndex < end)
        {
            end = bracketIndex;
        }

        return relative[..end];
    }

    private static string GetRelativePropertyKey(ChangeEntry entry)
    {
        var path = entry.PropertyPath;
        if (string.IsNullOrEmpty(path))
        {
            return entry.PropertyName;
        }

        var descPrefix = entry.RootElementDescription + ".";
        if (path.StartsWith(descPrefix, StringComparison.Ordinal))
        {
            return path[descPrefix.Length..];
        }

        var typePrefix = entry.RootElementTypeName + ".";
        if (path.StartsWith(typePrefix, StringComparison.Ordinal))
        {
            return path[typePrefix.Length..];
        }

        return path;
    }

    private static string GetEffectivePropertyName(ChangeEntry entry)
    {
        if (entry is { IsAttached: true, AvaloniaProperty: { } ap })
        {
            var dotIndex = entry.PropertyName.IndexOf('.');
            var baseName = dotIndex >= 0 ? entry.PropertyName[(dotIndex + 1)..] : entry.PropertyName;
            return $"{ap.OwnerType.Name}.{baseName}";
        }

        return entry.PropertyName;
    }

    private static string GetUnprefixedPropertyName(ChangeEntry entry)
    {
        if (entry is { IsAttached: true, AvaloniaProperty: not null })
        {
            var dotIndex = entry.PropertyName.IndexOf('.');
            return dotIndex >= 0 ? entry.PropertyName[(dotIndex + 1)..] : entry.PropertyName;
        }

        return entry.PropertyName;
    }

    private static Type? GetDeclaredType(ChangeEntry entry)
    {
        return entry.AvaloniaProperty?.PropertyType ?? entry.ClrProperty?.PropertyType ?? entry.ClrField?.FieldType;
    }

    private static string GetLocationKey(SourceLocation location)
    {
        return location.FilePath ?? location.SourceUri?.ToString() ?? location.DisplayText;
    }

    private static string FormatLocationPath(SourceLocation location)
    {
        if (!string.IsNullOrEmpty(location.FilePath))
        {
            return location.LineNumber > 0
                ? $"{location.FilePath}:{location.LineNumber}"
                : location.FilePath;
        }

        return location.DisplayText;
    }

    private static string FormatHeaderSourceLabel(ChangeEntry entry)
    {
        if (entry.SourceLocation is { } direct)
        {
            return direct.DisplayText;
        }

        if (entry.Context.NearestAncestorSource is { } ancestor)
        {
            return string.IsNullOrEmpty(entry.Context.NearestAncestorDescription)
                ? $"via {ancestor.DisplayText}"
                : $"via {entry.Context.NearestAncestorDescription} @ {ancestor.DisplayText}";
        }

        return "no direct XAML source";
    }

    private sealed record ConflictBucketKey(string SourceKey, int LineNumber, int LinePosition, string PropertyKey);

    private sealed record DeadElementKey(string Description, string SourceKey, int LineNumber, int LinePosition);

    private sealed record ElementChangeGroup(List<ChangeEntry> Entries);
}
