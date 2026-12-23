using Avalonia.Markup.Xaml.Styling;
using OpenDevTools.Avalonia.Internals;
using OpenDevTools.Avalonia.Services.SourceMapping;

namespace OpenDevTools.Avalonia.Inspection.Properties.ValueSource;

internal static class ResourceScopeResolver
{
    private const int MaxHostWalkDepth = 64;
    private const int MaxThemeVariantChainDepth = 8;

    private readonly record struct ResourceScopeVisit(
        IResourceDictionary? Dictionary,
        IResourceNode? CustomProvider,
        object OwnerHost,
        string OwnerLabel,
        ResourceScopeTier ScopeTier,
        int HostDepth,
        bool IsOwnedByTarget,
        ThemeVariant? MatchedThemeVariant);

    private sealed class ScopeWalkContext(
        ThemeVariant effectiveVariant,
        Func<ResourceScopeVisit, bool> visitor)
    {
        public ThemeVariant EffectiveVariant { get; } = effectiveVariant;

        public Func<ResourceScopeVisit, bool> Visitor { get; } = visitor;

        public HashSet<object> VisitedProviders { get; } = new(ReferenceEqualityComparer.Instance);

        public bool Stopped { get; set; }
    }

    public static ResourceLookupMatch? FindResourceProvider(
        AvaloniaObject target,
        object resourceKey,
        ThemeVariant? themeVariant = null,
        ISourceLocator? sourceLocator = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(resourceKey);

        var effectiveVariant = ResolveThemeVariant(target, themeVariant);
        ResourceLookupMatch? found = null;

        WalkResourceScopes(
            target,
            effectiveVariant,
            visit =>
            {
                if (visit.Dictionary is { } dict)
                {
                    if (!dict.ContainsKey(resourceKey))
                    {
                        return true;
                    }

                    object? directValue;
                    try
                    {
                        dict.TryGetResource(resourceKey, effectiveVariant, out directValue);
                    }
                    catch
                    {
                        directValue = null;
                    }

                    found = new ResourceLookupMatch(
                        resourceKey,
                        resourceKey.ToString() ?? string.Empty,
                        directValue,
                        directValue?.GetType(),
                        dict,
                        visit.OwnerHost,
                        visit.OwnerLabel,
                        visit.MatchedThemeVariant,
                        sourceLocator?.LocateResource(dict, resourceKey));
                    return false;
                }

                if (visit.CustomProvider is { } customProvider)
                {
                    object? customValue = null;
                    bool hasMatch;
                    try
                    {
                        hasMatch = customProvider.TryGetResource(resourceKey, effectiveVariant, out customValue);
                    }
                    catch
                    {
                        hasMatch = false;
                    }

                    if (hasMatch)
                    {
                        found = new ResourceLookupMatch(
                            resourceKey,
                            resourceKey.ToString() ?? string.Empty,
                            customValue,
                            customValue?.GetType(),
                            Dictionary: null,
                            visit.OwnerHost,
                            visit.OwnerLabel,
                            visit.MatchedThemeVariant,
                            SourceLocation: null);
                        return false;
                    }
                }

                return true;
            });

        return found;
    }

    public static ScopedResourcesSnapshot InspectScopedResources(
        AvaloniaObject target,
        ThemeVariant? themeVariant = null,
        ISourceLocator? sourceLocator = null)
    {
        ArgumentNullException.ThrowIfNull(target);

        var effectiveVariant = ResolveThemeVariant(target, themeVariant);
        var definitions = CollectDefinitions(target, effectiveVariant, sourceLocator, includeShadowed: true);
        return new ScopedResourcesSnapshot(effectiveVariant, definitions);
    }

    public static IReadOnlyList<ScopedResourceEntry> EnumerateScopedResources(
        AvaloniaObject target,
        Type targetPropertyType,
        ThemeVariant? themeVariant = null,
        ISourceLocator? sourceLocator = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(targetPropertyType);

        var effectiveVariant = ResolveThemeVariant(target, themeVariant);
        var effectiveTargetType = Nullable.GetUnderlyingType(targetPropertyType) ?? targetPropertyType;
        var definitions = CollectDefinitions(target, effectiveVariant, sourceLocator, includeShadowed: false);

        var result = new List<ScopedResourceEntry>(definitions.Count);
        foreach (var def in definitions)
        {
            result.Add(new ScopedResourceEntry(
                def.Key,
                def.KeyText,
                def.Value,
                def.ValueType,
                IsValueTypeCompatible(effectiveTargetType, def.Value),
                def.Dictionary,
                def.OwnerLabel,
                def.MatchedThemeVariant,
                def.SourceLocation));
        }

        result.Sort(static (left, right) =>
        {
            var compatCompare = right.IsTypeCompatible.CompareTo(left.IsTypeCompatible);
            return compatCompare != 0
                ? compatCompare
                : StringComparer.OrdinalIgnoreCase.Compare(left.KeyText, right.KeyText);
        });
        return result;
    }

    internal static bool IsValueTypeCompatible(Type effectiveTargetType, object? value)
    {
        if (value is null)
        {
            return false;
        }

        if (effectiveTargetType.IsInstanceOfType(value))
        {
            return true;
        }

        // DynamicResourceExpression automatically wraps Color values into SolidColorBrush for IBrush properties.
        return typeof(IBrush).IsAssignableFrom(effectiveTargetType) && value is Color;
    }

    private static List<InspectedResourceDefinition> CollectDefinitions(
        AvaloniaObject target,
        ThemeVariant effectiveVariant,
        ISourceLocator? sourceLocator,
        bool includeShadowed)
    {
        var winnersByKey = new Dictionary<object, string>();
        var results = new List<InspectedResourceDefinition>();

        WalkResourceScopes(
            target,
            effectiveVariant,
            visit =>
            {
                if (visit.Dictionary is not { } dict)
                {
                    return true;
                }

                // First match wins because we walk nearest host -> farthest host and reverse merged order.
                foreach (var key in dict.Keys)
                {
                    var isShadowed = winnersByKey.TryGetValue(key, out var winnerOwnerLabel);
                    if (isShadowed && !includeShadowed)
                    {
                        continue;
                    }

                    if (!isShadowed)
                    {
                        winnersByKey[key] = visit.OwnerLabel;
                    }

                    object? value;
                    try
                    {
                        dict.TryGetResource(key, effectiveVariant, out value);
                    }
                    catch
                    {
                        // Some theme dictionaries contain deferred entries that throw when materialized outside a control host.
                        value = null;
                    }

                    results.Add(new InspectedResourceDefinition(
                        key,
                        key.ToString() ?? string.Empty,
                        value,
                        value?.GetType(),
                        dict,
                        visit.OwnerHost,
                        visit.OwnerLabel,
                        visit.ScopeTier,
                        visit.HostDepth,
                        visit.IsOwnedByTarget,
                        visit.MatchedThemeVariant,
                        sourceLocator?.LocateResource(dict, key),
                        isShadowed,
                        winnerOwnerLabel));
                }

                return true;
            });

        return results;
    }

    private static void WalkResourceScopes(
        AvaloniaObject target,
        ThemeVariant effectiveVariant,
        Func<ResourceScopeVisit, bool> visitor)
    {
        var context = new ScopeWalkContext(effectiveVariant, visitor);
        var visitedHosts = new HashSet<object>(ReferenceEqualityComparer.Instance);

        object? current = target;
        var visitedApplication = false;
        var nextDepth = 0;

        for (var depth = 0; depth < MaxHostWalkDepth && current is not null && !context.Stopped; depth++)
        {
            if (!visitedHosts.Add(current))
            {
                break;
            }

            nextDepth = depth + 1;

            if (current is Application app)
            {
                visitedApplication = true;
                VisitApplication(context, app, depth, isOwnedByTarget: depth == 0);
                break;
            }

            var scopeTier = depth == 0 ? ResourceScopeTier.Local : ResourceScopeTier.Ancestor;
            var isOwnedByTarget = depth == 0;

            switch (current)
            {
                case StyledElement styled:
                    VisitStyledElement(context, styled, scopeTier, depth, isOwnedByTarget);
                    break;
                case IResourceDictionary hostDict:
                    VisitResourceProvider(
                        context,
                        hostDict,
                        hostDict,
                        AvaloniaInternals.FormatElementLabel(hostDict),
                        scopeTier,
                        depth,
                        isOwnedByTarget,
                        matchedVariant: null);
                    break;
                case IResourceHost host when host.HasResources:
                    if (!context.Visitor(new ResourceScopeVisit(
                            null,
                            host,
                            host,
                            AvaloniaInternals.FormatElementLabel(host),
                            scopeTier,
                            depth,
                            isOwnedByTarget,
                            MatchedThemeVariant: null)))
                    {
                        context.Stopped = true;
                    }

                    break;
            }

            current = GetNextResourceHost(current);
        }

        if (!context.Stopped && !visitedApplication && Application.Current is { } currentApp && visitedHosts.Add(currentApp))
        {
            VisitApplication(context, currentApp, nextDepth, isOwnedByTarget: false);
        }
    }

    private static void VisitApplication(
        ScopeWalkContext context,
        Application app,
        int hostDepth,
        bool isOwnedByTarget)
    {
        var appLabel = AvaloniaInternals.FormatElementLabel(app);
        if (((IResourceNode)app).HasResources)
        {
            VisitResourceProvider(context, app.Resources, app, appLabel, ResourceScopeTier.Application, hostDepth, isOwnedByTarget, matchedVariant: null);
        }

        if (!context.Stopped && ((IStyleHost)app).IsStylesInitialized)
        {
            VisitStyles(context, app.Styles, app, appLabel, ResourceScopeTier.Application, hostDepth, isOwnedByTarget);
        }
    }

    private static void VisitStyledElement(
        ScopeWalkContext context,
        StyledElement styled,
        ResourceScopeTier scopeTier,
        int hostDepth,
        bool isOwnedByTarget)
    {
        // Note: Avalonia's StyledElement.TryGetResource only searches Resources and Styles (never Theme / ControlTheme.Resources).
        var hostLabel = AvaloniaInternals.FormatElementLabel(styled);
        if (((IResourceNode)styled).HasResources)
        {
            VisitResourceProvider(context, styled.Resources, styled, hostLabel, scopeTier, hostDepth, isOwnedByTarget, matchedVariant: null);
        }

        if (!context.Stopped && ((IStyleHost)styled).IsStylesInitialized)
        {
            VisitStyles(context, styled.Styles, styled, hostLabel, scopeTier, hostDepth, isOwnedByTarget);
        }
    }

    private static void VisitStyles(
        ScopeWalkContext context,
        global::Avalonia.Styling.Styles styles,
        object ownerHost,
        string hostLabel,
        ResourceScopeTier scopeTier,
        int hostDepth,
        bool isOwnedByTarget)
    {
        if (((IResourceNode)styles).HasResources)
        {
            VisitResourceProvider(context, styles.Resources, ownerHost, $"{hostLabel}.Styles", scopeTier, hostDepth, isOwnedByTarget, matchedVariant: null);
        }

        // Reverse order: later styles override earlier styles in Avalonia.
        for (var i = styles.Count - 1; i >= 0 && !context.Stopped; i--)
        {
            VisitStyle(context, styles[i], ownerHost, hostLabel, scopeTier, hostDepth, isOwnedByTarget);
        }
    }

    private static void VisitStyle(
        ScopeWalkContext context,
        IStyle style,
        object ownerHost,
        string hostLabel,
        ResourceScopeTier scopeTier,
        int hostDepth,
        bool isOwnedByTarget)
    {
        if (context.Stopped || !context.VisitedProviders.Add(style))
        {
            return;
        }

        switch (style)
        {
            case StyleInclude include:
            {
                if (TryGetLoadedStyle(include) is { } loaded)
                {
                    VisitStyle(context, loaded, ownerHost, FormatIncludeLabel(include.Source, hostLabel), scopeTier, hostDepth, isOwnedByTarget);
                }

                break;
            }
            case global::Avalonia.Styling.Styles nestedStyles:
                VisitStyles(context, nestedStyles, ownerHost, hostLabel, scopeTier, hostDepth, isOwnedByTarget);
                break;
            case StyleBase styleBase:
            {
                var label = styleBase is ControlTheme ct ? FormatThemeLabel(ct, hostLabel) : hostLabel;
                if (((IResourceNode)styleBase).HasResources)
                {
                    VisitResourceProvider(context, styleBase.Resources, ownerHost, label, scopeTier, hostDepth, isOwnedByTarget, matchedVariant: null);
                }

                // Forward order: Avalonia's StyleBase.TryGetResource walks _children from 0 to Count - 1.
                if (!context.Stopped && AvaloniaInternals.HasStyleChildren(styleBase))
                {
                    var children = styleBase.Children;
                    for (var i = 0; i < children.Count && !context.Stopped; i++)
                    {
                        VisitStyle(context, children[i], ownerHost, label, scopeTier, hostDepth, isOwnedByTarget);
                    }
                }

                break;
            }
        }
    }

    private static void VisitResourceProvider(
        ScopeWalkContext context,
        IResourceProvider provider,
        object ownerHost,
        string ownerLabel,
        ResourceScopeTier scopeTier,
        int hostDepth,
        bool isOwnedByTarget,
        ThemeVariant? matchedVariant)
    {
        if (context.Stopped || !context.VisitedProviders.Add(provider))
        {
            return;
        }

        switch (provider)
        {
            case ResourceInclude include:
            {
                if (TryGetLoadedResource(include) is { } loaded)
                {
                    VisitResourceProvider(
                        context,
                        loaded,
                        ownerHost,
                        FormatIncludeLabel(include.Source, ownerLabel),
                        scopeTier,
                        hostDepth,
                        isOwnedByTarget,
                        matchedVariant);
                }

                break;
            }
            case IResourceDictionary dict:
                VisitDictionary(context, dict, ownerHost, ownerLabel, scopeTier, hostDepth, isOwnedByTarget, matchedVariant);
                break;
            default:
                if (!context.Visitor(new ResourceScopeVisit(null, provider, ownerHost, ownerLabel, scopeTier, hostDepth, isOwnedByTarget, matchedVariant)))
                {
                    context.Stopped = true;
                }

                break;
        }
    }

    private static void VisitDictionary(
        ScopeWalkContext context,
        IResourceDictionary dict,
        object ownerHost,
        string ownerLabel,
        ResourceScopeTier scopeTier,
        int hostDepth,
        bool isOwnedByTarget,
        ThemeVariant? matchedVariant)
    {
        // 1. Direct own keys take precedence over theme/merged dictionaries.
        if (dict.Count > 0 &&
            !context.Visitor(new ResourceScopeVisit(dict, null, ownerHost, ownerLabel, scopeTier, hostDepth, isOwnedByTarget, matchedVariant)))
        {
            context.Stopped = true;
            return;
        }

        // 2. Theme dictionaries: walk full ThemeVariant.InheritVariant chain, falling back to Default.
        if (!context.Stopped && dict.ThemeDictionaries.Count > 0)
        {
            VisitThemeDictionaries(context, dict, ownerHost, ownerLabel, scopeTier, hostDepth, isOwnedByTarget);
        }

        // 3. Merged dictionaries in reverse order (later merged dictionaries override earlier ones).
        for (var i = dict.MergedDictionaries.Count - 1; i >= 0 && !context.Stopped; i--)
        {
            VisitResourceProvider(
                context,
                dict.MergedDictionaries[i],
                ownerHost,
                ownerLabel,
                scopeTier,
                hostDepth,
                isOwnedByTarget,
                matchedVariant);
        }
    }

    private static void VisitThemeDictionaries(
        ScopeWalkContext context,
        IResourceDictionary dict,
        object ownerHost,
        string ownerLabel,
        ResourceScopeTier scopeTier,
        int hostDepth,
        bool isOwnedByTarget)
    {
        var visitedDefault = false;
        var candidate = context.EffectiveVariant;
        var visitedVariants = new List<ThemeVariant>(MaxThemeVariantChainDepth);

        for (var depth = 0; depth < MaxThemeVariantChainDepth && candidate is not null && !context.Stopped; depth++)
        {
            if (visitedVariants.Contains(candidate))
            {
                break;
            }

            visitedVariants.Add(candidate);
            if (candidate == ThemeVariant.Default)
            {
                visitedDefault = true;
            }

            if (dict.ThemeDictionaries.TryGetValue(candidate, out var themeProvider))
            {
                VisitThemeProvider(context, themeProvider, ownerHost, ownerLabel, scopeTier, hostDepth, isOwnedByTarget, candidate);
            }

            candidate = candidate.InheritVariant;
        }

        if (!context.Stopped &&
            !visitedDefault &&
            dict.ThemeDictionaries.TryGetValue(ThemeVariant.Default, out var defaultProvider))
        {
            VisitThemeProvider(context, defaultProvider, ownerHost, ownerLabel, scopeTier, hostDepth, isOwnedByTarget, ThemeVariant.Default);
        }
    }

    private static void VisitThemeProvider(
        ScopeWalkContext context,
        IThemeVariantProvider provider,
        object ownerHost,
        string ownerLabel,
        ResourceScopeTier scopeTier,
        int hostDepth,
        bool isOwnedByTarget,
        ThemeVariant themeKey)
    {
        if (context.Stopped)
        {
            return;
        }

        var labeledOwner = $"{ownerLabel} ({themeKey})";
        VisitResourceProvider(
            context,
            provider,
            ownerHost,
            labeledOwner,
            scopeTier,
            hostDepth,
            isOwnedByTarget,
            matchedVariant: themeKey);
    }

    private static IStyle? TryGetLoadedStyle(StyleInclude include)
    {
        if (include.Source is null)
        {
            return null;
        }

        try
        {
            return include.Loaded;
        }
        catch
        {
            return null;
        }
    }

    private static IResourceProvider? TryGetLoadedResource(ResourceInclude include)
    {
        if (include.Source is null)
        {
            return null;
        }

        try
        {
            return include.Loaded;
        }
        catch
        {
            return null;
        }
    }

    private static ThemeVariant ResolveThemeVariant(AvaloniaObject target, ThemeVariant? explicitVariant)
    {
        if (explicitVariant is not null)
        {
            return explicitVariant;
        }

        if (target is IThemeVariantHost { ActualThemeVariant: { } hostVariant })
        {
            return hostVariant;
        }

        return Application.Current?.ActualThemeVariant ?? ThemeVariant.Default;
    }

    private static object? GetNextResourceHost(object current)
    {
        if (current is IStyleHost { StylingParent: { } stylingParent })
        {
            return stylingParent;
        }

        if (current is Visual visual && visual.GetVisualParent() is { } visualParent)
        {
            return visualParent;
        }

        return current is StyledElement { Parent: { } logicalParent } ? logicalParent : null;
    }

    private static string FormatThemeLabel(ControlTheme theme, string fallbackHostLabel)
    {
        return theme.TargetType is { } targetType
            ? $"ControlTheme({targetType.Name})"
            : fallbackHostLabel;
    }

    private static string FormatIncludeLabel(Uri? source, string fallback)
    {
        if (source is null)
        {
            return fallback;
        }

        var text = source.IsAbsoluteUri ? source.AbsolutePath : source.OriginalString;
        var slashIndex = text.LastIndexOf('/');
        var fileName = slashIndex >= 0 && slashIndex + 1 < text.Length
            ? text[(slashIndex + 1)..]
            : text;
        return string.IsNullOrEmpty(fileName) ? fallback : fileName;
    }
}
