using System.Reflection;
using System.Runtime.CompilerServices;
using Avalonia.Data.Converters;
using Avalonia.LogicalTree;
using OpenDevTools.Avalonia.Internals;

namespace OpenDevTools.Avalonia.Inspection.Properties.ValueSource;

internal sealed class BindingEditorViewModel : ObservableObject, IExpressionEditorViewModel
{
    private static readonly BindingSourceEditorMode[] DefaultSourceModes =
    [
        BindingSourceEditorMode.DataContext,
        BindingSourceEditorMode.ElementName,
        BindingSourceEditorMode.Self,
        BindingSourceEditorMode.TemplatedParent,
        BindingSourceEditorMode.FindAncestor,
    ];

    private static readonly BindingMode[] DefaultModes =
    [
        BindingMode.Default,
        BindingMode.OneWay,
        BindingMode.TwoWay,
        BindingMode.OneTime,
        BindingMode.OneWayToSource,
    ];

    private static readonly UpdateSourceTrigger[] DefaultTriggers =
    [
        UpdateSourceTrigger.Default,
        UpdateSourceTrigger.PropertyChanged,
        UpdateSourceTrigger.LostFocus,
        UpdateSourceTrigger.Explicit,
    ];

    private readonly AvaloniaObject? _target;
    private readonly AvaloniaProperty? _property;
    private readonly Action _clearValidationError;

    private object? _preservedExplicitSource;
    private bool _keepPreservedExplicitSource = true;
    private string _pathInput = string.Empty;
    private BindingSourceEditorMode _sourceMode = BindingSourceEditorMode.DataContext;
    private string _elementNameInput = string.Empty;
    private string _ancestorTypeInput = string.Empty;
    private string _ancestorLevelInput = "1";
    private BindingMode _modeInput = BindingMode.Default;
    private UpdateSourceTrigger _triggerInput = UpdateSourceTrigger.Default;
    private string _stringFormatInput = string.Empty;
    private string _delayInput = "0";
    private string _fallbackInput = string.Empty;
    private string _targetNullInput = string.Empty;
    private bool _showCompiledConversionNotice;
    private string? _nonEditableBindingWarning;

    public BindingEditorViewModel(
        AvaloniaObject? target,
        AvaloniaProperty? property,
        Action clearValidationError)
    {
        _target = target;
        _property = property;
        _clearValidationError = clearValidationError;

        PreservedConverter = new PreservedConverterState<IValueConverter>(() => RaisePropertyChanged(nameof(LivePreviewXaml)));
        AncestorTypeCandidates = CollectAncestorTypeCandidates(target);
    }

    public EditableExpressionKind Kind => EditableExpressionKind.Binding;

    public PreservedConverterState<IValueConverter> PreservedConverter { get; }

    public IReadOnlyList<BindingSourceEditorMode> SourceModes => DefaultSourceModes;

    public IReadOnlyList<BindingMode> Modes => DefaultModes;

    public IReadOnlyList<UpdateSourceTrigger> Triggers => DefaultTriggers;

    public IReadOnlyList<string> AncestorTypeCandidates { get; }

    public bool ShowCompiledConversionNotice
    {
        get => _showCompiledConversionNotice;
        private set => SetProperty(ref _showCompiledConversionNotice, value);
    }

    public string? NonEditableBindingWarning
    {
        get => _nonEditableBindingWarning;
        private set
        {
            if (SetProperty(ref _nonEditableBindingWarning, value))
            {
                RaisePropertyChanged(nameof(HasNonEditableBindingWarning));
            }
        }
    }

    public bool HasNonEditableBindingWarning => !string.IsNullOrEmpty(_nonEditableBindingWarning);

    public bool HasPreservedExplicitSource => _preservedExplicitSource is not null && _sourceMode == BindingSourceEditorMode.DataContext;

    public string PreservedExplicitSourceName => _preservedExplicitSource is not null
        ? AvaloniaInternals.FormatElementLabel(_preservedExplicitSource)
        : string.Empty;

    public bool KeepPreservedExplicitSource
    {
        get => _keepPreservedExplicitSource;
        set => SetInput(ref _keepPreservedExplicitSource, value);
    }

    public string PathInput
    {
        get => _pathInput;
        set => SetInput(ref _pathInput, value);
    }

    public BindingSourceEditorMode SourceMode
    {
        get => _sourceMode;
        set
        {
            if (SetInput(ref _sourceMode, value))
            {
                RaisePropertyChanged(nameof(IsElementNameMode));
                RaisePropertyChanged(nameof(IsFindAncestorMode));
                RaisePropertyChanged(nameof(HasPreservedExplicitSource));
            }
        }
    }

    public bool IsElementNameMode => _sourceMode == BindingSourceEditorMode.ElementName;

    public bool IsFindAncestorMode => _sourceMode == BindingSourceEditorMode.FindAncestor;

    public string ElementNameInput
    {
        get => _elementNameInput;
        set => SetInput(ref _elementNameInput, value);
    }

    public string AncestorTypeInput
    {
        get => _ancestorTypeInput;
        set => SetInput(ref _ancestorTypeInput, value);
    }

    public string AncestorLevelInput
    {
        get => _ancestorLevelInput;
        set => SetInput(ref _ancestorLevelInput, value);
    }

    public BindingMode ModeInput
    {
        get => _modeInput;
        set => SetInput(ref _modeInput, value);
    }

    public UpdateSourceTrigger TriggerInput
    {
        get => _triggerInput;
        set => SetInput(ref _triggerInput, value);
    }

    public string StringFormatInput
    {
        get => _stringFormatInput;
        set => SetInput(ref _stringFormatInput, value);
    }

    public string DelayInput
    {
        get => _delayInput;
        set => SetInput(ref _delayInput, value);
    }

    public string FallbackInput
    {
        get => _fallbackInput;
        set => SetInput(ref _fallbackInput, value);
    }

    public string TargetNullInput
    {
        get => _targetNullInput;
        set => SetInput(ref _targetNullInput, value);
    }

    public string LivePreviewXaml => BuildPreviewXaml();

    public void SyncFromProvenance(
        PropertyValueProvenance? provenance,
        PropertyExpressionRecipe? lastRecipe,
        bool resetInputs)
    {
        SyncPreservedState(provenance, lastRecipe);

        if (!resetInputs)
        {
            if (provenance?.Binding is null)
            {
                ShowCompiledConversionNotice = false;
                NonEditableBindingWarning = null;
            }

            return;
        }

        _elementNameInput = string.Empty;
        _ancestorTypeInput = string.Empty;
        _ancestorLevelInput = "1";

        if (lastRecipe is ReflectionBindingRecipe bindingRecipe)
        {
            _pathInput = bindingRecipe.Path;
            _modeInput = bindingRecipe.Mode;
            _triggerInput = bindingRecipe.UpdateSourceTrigger;
            _stringFormatInput = bindingRecipe.StringFormat ?? string.Empty;
            _delayInput = bindingRecipe.Delay.ToString(CultureInfo.InvariantCulture);
            _fallbackInput = PopoverValueFormatting.FormatEditableOptionalValue(bindingRecipe.FallbackValue);
            _targetNullInput = PopoverValueFormatting.FormatEditableOptionalValue(bindingRecipe.TargetNullValue);
            ApplySourceModeFromRecipe(bindingRecipe);
            _showCompiledConversionNotice = bindingRecipe.WasConvertedFromCompiled;
            _nonEditableBindingWarning = null;
        }
        else if (provenance?.Binding is { } bd)
        {
            _pathInput = bd.Path;
            _modeInput = bd.Mode;
            _triggerInput = bd.UpdateSourceTrigger;
            _stringFormatInput = bd.StringFormat ?? string.Empty;
            _delayInput = ((int)Math.Round(bd.Delay.TotalMilliseconds)).ToString(CultureInfo.InvariantCulture);
            _fallbackInput = PopoverValueFormatting.FormatEditableOptionalValue(PropertyExpressionRecipe.FromBindingValue(bd.FallbackValue));
            _targetNullInput = PopoverValueFormatting.FormatEditableOptionalValue(PropertyExpressionRecipe.FromBindingValue(bd.TargetNullValue));
            _sourceMode = BindingSourceEditorMode.DataContext;
            _showCompiledConversionNotice = bd.Kind == PropertyExpressionKind.CompiledBinding;
            _nonEditableBindingWarning = bd.CanEditAsReflectionBinding ? null : bd.NonEditableReason;
        }
        else
        {
            _showCompiledConversionNotice = false;
            _nonEditableBindingWarning = null;
        }

        RaiseAllInputPropertiesChanged();
    }

    public void EnsureCatalogLoaded()
    {
    }

    public void InvalidateCatalog()
    {
    }

    public PropertyExpressionRecipe? TryBuildRecipe(out string? error)
    {
        error = null;
        if (_target is null || _property is null)
        {
            error = "Target property is unavailable.";
            return null;
        }

        RelativeSource? relativeSource = null;
        string? elementName = null;
        switch (_sourceMode)
        {
            case BindingSourceEditorMode.ElementName:
                if (string.IsNullOrWhiteSpace(_elementNameInput))
                {
                    error = "ElementName cannot be empty.";
                    return null;
                }

                elementName = _elementNameInput.Trim();
                break;
            case BindingSourceEditorMode.Self:
                relativeSource = new RelativeSource(RelativeSourceMode.Self);
                break;
            case BindingSourceEditorMode.TemplatedParent:
                relativeSource = new RelativeSource(RelativeSourceMode.TemplatedParent);
                break;
            case BindingSourceEditorMode.FindAncestor:
                if (string.IsNullOrWhiteSpace(_ancestorTypeInput))
                {
                    error = "Ancestor type cannot be empty.";
                    return null;
                }

                if (!int.TryParse(_ancestorLevelInput.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var ancestorLevel) ||
                    ancestorLevel < 1)
                {
                    error = "Ancestor level must be a positive integer (>= 1).";
                    return null;
                }

                var ancestorType = ResolveAncestorType(_target, _ancestorTypeInput.Trim());
                if (ancestorType is null)
                {
                    error = $"Could not resolve ancestor type '{_ancestorTypeInput.Trim()}'.";
                    return null;
                }

                relativeSource = new RelativeSource(RelativeSourceMode.FindAncestor)
                {
                    AncestorType = ancestorType,
                    AncestorLevel = ancestorLevel,
                };
                break;
        }

        var delayMs = 0;
        var delayText = _delayInput.Trim();
        if (delayText.Length > 0 &&
            (!int.TryParse(delayText, NumberStyles.Integer, CultureInfo.InvariantCulture, out delayMs) || delayMs < 0))
        {
            error = "Delay must be a non-negative integer (milliseconds).";
            return null;
        }

        if (!PopoverValueFormatting.TryParseOptionalPropertyValue(_fallbackInput, _property.PropertyType, out var fallbackValue, out var fbError))
        {
            error = $"Invalid FallbackValue: {fbError}";
            return null;
        }

        if (!PopoverValueFormatting.TryParseOptionalPropertyValue(_targetNullInput, _property.PropertyType, out var targetNullValue, out var tnError))
        {
            error = $"Invalid TargetNullValue: {tnError}";
            return null;
        }

        var explicitSource = _sourceMode == BindingSourceEditorMode.DataContext && _keepPreservedExplicitSource
            ? _preservedExplicitSource
            : null;
        var stringFormat = string.IsNullOrEmpty(_stringFormatInput) ? null : _stringFormatInput;

        return new ReflectionBindingRecipe(
            _pathInput.Trim(),
            _modeInput,
            _triggerInput,
            stringFormat,
            fallbackValue,
            targetNullValue,
            delayMs,
            PreservedConverter.KeepPreserved ? PreservedConverter.Converter : null,
            PreservedConverter.KeepPreserved ? PreservedConverter.Parameter : null,
            PreservedConverter.KeepPreserved ? PreservedConverter.Culture : null,
            explicitSource,
            relativeSource,
            elementName);
    }

    public void ClearReferences()
    {
        PreservedConverter.Clear();
        _preservedExplicitSource = null;
        _keepPreservedExplicitSource = false;
    }

    private void SyncPreservedState(PropertyValueProvenance? provenance, PropertyExpressionRecipe? lastRecipe)
    {
        if (lastRecipe is ReflectionBindingRecipe bindingRecipe)
        {
            PreservedConverter.Sync(bindingRecipe.Converter, bindingRecipe.ConverterParameter, bindingRecipe.ConverterCulture);
            UpdatePreservedExplicitSource(bindingRecipe.Source);
        }
        else if (provenance?.Binding is { } bd)
        {
            PreservedConverter.Sync(bd.Converter, bd.ConverterParameter, bd.ConverterCulture);
            UpdatePreservedExplicitSource(null);
        }
        else
        {
            PreservedConverter.Clear();
            UpdatePreservedExplicitSource(null);
        }
    }

    private void UpdatePreservedExplicitSource(object? nextSource)
    {
        var changed = !ReferenceEquals(_preservedExplicitSource, nextSource);
        _preservedExplicitSource = nextSource;
        if (nextSource is null)
        {
            _keepPreservedExplicitSource = false;
        }
        else if (changed)
        {
            _keepPreservedExplicitSource = true;
        }

        RaisePropertyChanged(nameof(HasPreservedExplicitSource));
        RaisePropertyChanged(nameof(PreservedExplicitSourceName));
        RaisePropertyChanged(nameof(KeepPreservedExplicitSource));
    }

    private void ApplySourceModeFromRecipe(ReflectionBindingRecipe recipe)
    {
        if (!string.IsNullOrEmpty(recipe.ElementName))
        {
            _sourceMode = BindingSourceEditorMode.ElementName;
            _elementNameInput = recipe.ElementName;
            return;
        }

        if (recipe.RelativeSource is { } rel)
        {
            switch (rel.Mode)
            {
                case RelativeSourceMode.Self:
                    _sourceMode = BindingSourceEditorMode.Self;
                    return;
                case RelativeSourceMode.TemplatedParent:
                    _sourceMode = BindingSourceEditorMode.TemplatedParent;
                    return;
                case RelativeSourceMode.FindAncestor:
                    _sourceMode = BindingSourceEditorMode.FindAncestor;
                    _ancestorTypeInput = rel.AncestorType?.Name ?? string.Empty;
                    _ancestorLevelInput = Math.Max(1, rel.AncestorLevel).ToString(CultureInfo.InvariantCulture);
                    return;
            }
        }

        _sourceMode = BindingSourceEditorMode.DataContext;
    }

    private string BuildPreviewXaml()
    {
        var parts = new List<string>(8);
        var path = _pathInput.Trim();
        if (path.Length > 0)
        {
            parts.Add(path);
        }

        switch (_sourceMode)
        {
            case BindingSourceEditorMode.ElementName when !string.IsNullOrWhiteSpace(_elementNameInput):
                parts.Add($"ElementName={_elementNameInput.Trim()}");
                break;
            case BindingSourceEditorMode.Self:
                parts.Add("RelativeSource={RelativeSource Self}");
                break;
            case BindingSourceEditorMode.TemplatedParent:
                parts.Add("RelativeSource={RelativeSource TemplatedParent}");
                break;
            case BindingSourceEditorMode.FindAncestor:
            {
                // Avoid scanning loaded assemblies on every keystroke; resolve only on Apply.
                var level = int.TryParse(_ancestorLevelInput.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedLevel) && parsedLevel >= 1
                    ? parsedLevel
                    : 1;
                var typeName = _ancestorTypeInput.Trim();
                if (typeName.Length > 0)
                {
                    parts.Add(level > 1
                        ? $"RelativeSource={{RelativeSource AncestorType={typeName}, AncestorLevel={level}}}"
                        : $"RelativeSource={{RelativeSource AncestorType={typeName}}}");
                }
                else
                {
                    parts.Add(level > 1
                        ? $"RelativeSource={{RelativeSource FindAncestor, AncestorLevel={level}}}"
                        : "RelativeSource={RelativeSource FindAncestor}");
                }

                break;
            }
        }

        if (_modeInput != BindingMode.Default)
        {
            parts.Add($"Mode={_modeInput}");
        }

        if (_triggerInput != UpdateSourceTrigger.Default)
        {
            parts.Add($"UpdateSourceTrigger={_triggerInput}");
        }

        if (int.TryParse(_delayInput.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var delayMs) && delayMs > 0)
        {
            parts.Add($"Delay={delayMs}");
        }

        if (!string.IsNullOrEmpty(_stringFormatInput))
        {
            parts.Add($"StringFormat={PropertyExpressionRecipe.FormatMarkupArgument(_stringFormatInput)}");
        }

        AppendOptionalPreviewPart(parts, "FallbackValue", _fallbackInput);
        AppendOptionalPreviewPart(parts, "TargetNullValue", _targetNullInput);

        return parts.Count == 0 ? "{Binding}" : $"{{Binding {string.Join(", ", parts)}}}";
    }

    private void AppendOptionalPreviewPart(List<string> parts, string attributeName, string rawInput)
    {
        if (string.IsNullOrWhiteSpace(rawInput))
        {
            return;
        }

        if (_property is not null &&
            PopoverValueFormatting.TryParseOptionalPropertyValue(rawInput, _property.PropertyType, out var parsed, out _) &&
            parsed.HasValue)
        {
            parts.Add($"{attributeName}={PropertyExpressionRecipe.FormatFallbackLiteral(parsed.Value)}");
        }
        else
        {
            parts.Add($"{attributeName}={PropertyExpressionRecipe.FormatMarkupArgument(rawInput.Trim())}");
        }
    }

    private bool SetInput<T>(
        ref T field,
        T value,
        bool affectsPreview = true,
        [CallerMemberName] string? propertyName = null)
    {
        if (!SetProperty(ref field, value, propertyName))
        {
            return false;
        }

        _clearValidationError();
        if (affectsPreview)
        {
            RaisePropertyChanged(nameof(LivePreviewXaml));
        }

        return true;
    }

    private void RaiseAllInputPropertiesChanged()
    {
        RaisePropertyChanged(nameof(PathInput));
        RaisePropertyChanged(nameof(SourceMode));
        RaisePropertyChanged(nameof(IsElementNameMode));
        RaisePropertyChanged(nameof(IsFindAncestorMode));
        RaisePropertyChanged(nameof(ElementNameInput));
        RaisePropertyChanged(nameof(AncestorTypeInput));
        RaisePropertyChanged(nameof(AncestorLevelInput));
        RaisePropertyChanged(nameof(ModeInput));
        RaisePropertyChanged(nameof(TriggerInput));
        RaisePropertyChanged(nameof(StringFormatInput));
        RaisePropertyChanged(nameof(DelayInput));
        RaisePropertyChanged(nameof(FallbackInput));
        RaisePropertyChanged(nameof(TargetNullInput));
        RaisePropertyChanged(nameof(ShowCompiledConversionNotice));
        RaisePropertyChanged(nameof(NonEditableBindingWarning));
        RaisePropertyChanged(nameof(HasNonEditableBindingWarning));
        RaisePropertyChanged(nameof(HasPreservedExplicitSource));
        RaisePropertyChanged(nameof(LivePreviewXaml));
    }

    private static List<string> CollectAncestorTypeCandidates(AvaloniaObject? target)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var names = new List<string>();

        void AddAncestorType(Type type)
        {
            var current = type;
            while (current is not null && typeof(AvaloniaObject).IsAssignableFrom(current))
            {
                if (seen.Add(current.Name))
                {
                    names.Add(current.Name);
                }

                current = current.BaseType;
            }
        }

        if (target is Visual visual)
        {
            foreach (var ancestor in visual.GetVisualAncestors())
            {
                AddAncestorType(ancestor.GetType());
            }
        }

        if (target is StyledElement styled)
        {
            foreach (var ancestor in styled.GetLogicalAncestors())
            {
                AddAncestorType(ancestor.GetType());
            }
        }

        return names;
    }

    internal static Type? ResolveAncestorType(AvaloniaObject target, string typeName)
    {
        static Type? MatchHierarchy(Type type, string name)
        {
            var current = type;
            while (current is not null && typeof(AvaloniaObject).IsAssignableFrom(current))
            {
                if (string.Equals(current.Name, name, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(current.FullName, name, StringComparison.OrdinalIgnoreCase))
                {
                    return current;
                }

                current = current.BaseType;
            }

            return null;
        }

        if (target is Visual visual)
        {
            foreach (var ancestor in visual.GetVisualAncestors())
            {
                if (MatchHierarchy(ancestor.GetType(), typeName) is { } matched)
                {
                    return matched;
                }
            }
        }

        if (target is StyledElement styled)
        {
            foreach (var ancestor in styled.GetLogicalAncestors())
            {
                if (MatchHierarchy(ancestor.GetType(), typeName) is { } matched)
                {
                    return matched;
                }
            }
        }

        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            Type?[] types;
            try
            {
                types = assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                types = ex.Types;
            }
            catch
            {
                continue;
            }

            foreach (var candidate in types)
            {
                if (candidate is null || !typeof(AvaloniaObject).IsAssignableFrom(candidate))
                {
                    continue;
                }

                if (string.Equals(candidate.Name, typeName, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(candidate.FullName, typeName, StringComparison.OrdinalIgnoreCase))
                {
                    return candidate;
                }
            }
        }

        return null;
    }
}
