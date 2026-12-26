using System.Collections.ObjectModel;
using Avalonia.Data.Converters;

namespace OpenDevTools.Avalonia.Inspection.Properties.ValueSource;

internal sealed class MultiBindingChildEditorItem : ObservableObject
{
    private int _index;
    private string _path;
    private bool _isModified;

    public MultiBindingChildEditorItem(
        int index,
        BindingBase? originalBinding,
        string originalSummary,
        bool isEditableBinding,
        string path,
        Action<MultiBindingChildEditorItem> removeAction)
    {
        _index = index;
        OriginalBinding = originalBinding;
        OriginalSummary = originalSummary;
        IsEditableBinding = isEditableBinding;
        _path = path;
        RemoveCommand = new RelayCommand(() => removeAction(this));
    }

    public BindingBase? OriginalBinding { get; }

    public string OriginalSummary { get; }

    public bool IsEditableBinding { get; }

    public int Index
    {
        get => _index;
        set
        {
            if (SetProperty(ref _index, value))
            {
                RaisePropertyChanged(nameof(IndexLabel));
            }
        }
    }

    public string IndexLabel => $"[{_index}]";

    public string Path
    {
        get => _path;
        set
        {
            if (SetProperty(ref _path, value))
            {
                IsModified = true;
            }
        }
    }

    public bool IsModified
    {
        get => _isModified;
        set => SetProperty(ref _isModified, value);
    }

    public RelayCommand RemoveCommand { get; }
}

internal sealed class MultiBindingEditorViewModel : ObservableObject, IExpressionEditorViewModel
{
    private readonly AvaloniaProperty? _property;
    private readonly Action _clearValidationError;

    private string _stringFormatInput = string.Empty;
    private string _fallbackInput = string.Empty;
    private string _targetNullInput = string.Empty;
    private BindingMode _preservedMode = BindingMode.Default;
    private RelativeSource? _preservedRelativeSource;

    public MultiBindingEditorViewModel(AvaloniaProperty? property, Action clearValidationError)
    {
        _property = property;
        _clearValidationError = clearValidationError;
        PreservedConverter = new PreservedConverterState<IMultiValueConverter>();
        AddChildCommand = new RelayCommand(AddChild);
    }

    public EditableExpressionKind Kind => EditableExpressionKind.MultiBinding;

    public PreservedConverterState<IMultiValueConverter> PreservedConverter { get; }

    public ObservableCollection<MultiBindingChildEditorItem> Children { get; } = [];

    public string StringFormatInput
    {
        get => _stringFormatInput;
        set
        {
            if (SetProperty(ref _stringFormatInput, value))
            {
                _clearValidationError();
            }
        }
    }

    public string FallbackInput
    {
        get => _fallbackInput;
        set
        {
            if (SetProperty(ref _fallbackInput, value))
            {
                _clearValidationError();
            }
        }
    }

    public string TargetNullInput
    {
        get => _targetNullInput;
        set
        {
            if (SetProperty(ref _targetNullInput, value))
            {
                _clearValidationError();
            }
        }
    }

    public RelayCommand AddChildCommand { get; }

    public void SyncFromProvenance(
        PropertyValueProvenance? provenance,
        PropertyExpressionRecipe? lastRecipe,
        bool resetInputs)
    {
        if (lastRecipe is MultiBindingRecipe multiRecipe)
        {
            PreservedConverter.Sync(multiRecipe.Converter, multiRecipe.ConverterParameter, multiRecipe.ConverterCulture);
            _preservedMode = multiRecipe.Mode;
            _preservedRelativeSource = multiRecipe.RelativeSource;
            if (!resetInputs)
            {
                return;
            }

            _stringFormatInput = multiRecipe.StringFormat ?? string.Empty;
            _fallbackInput = PopoverValueFormatting.FormatEditableOptionalValue(multiRecipe.FallbackValue);
            _targetNullInput = PopoverValueFormatting.FormatEditableOptionalValue(multiRecipe.TargetNullValue);
            Children.Clear();
            for (var i = 0; i < multiRecipe.Bindings.Count; i++)
            {
                Children.Add(CreateChildEditorItem(i, multiRecipe.Bindings[i]));
            }
        }
        else if (provenance?.MultiBinding is { } multiDetails)
        {
            PreservedConverter.Sync(multiDetails.Converter, multiDetails.ConverterParameter, multiDetails.ConverterCulture);
            _preservedMode = BindingMode.Default;
            _preservedRelativeSource = null;
            if (!resetInputs)
            {
                return;
            }

            _stringFormatInput = multiDetails.StringFormat ?? string.Empty;
            _fallbackInput = PopoverValueFormatting.FormatEditableOptionalValue(PropertyExpressionRecipe.FromBindingValue(multiDetails.FallbackValue));
            _targetNullInput = PopoverValueFormatting.FormatEditableOptionalValue(PropertyExpressionRecipe.FromBindingValue(multiDetails.TargetNullValue));
            Children.Clear();
            for (var i = 0; i < multiDetails.Children.Count; i++)
            {
                var child = multiDetails.Children[i];
                var initialPath = child.BindingDetails?.Path ?? child.Summary;
                var isEditable = child.OriginalBinding is ReflectionBinding or CompiledBinding;
                Children.Add(new MultiBindingChildEditorItem(
                    i,
                    child.OriginalBinding,
                    child.XamlText ?? child.Summary,
                    isEditable,
                    initialPath,
                    RemoveChild));
            }
        }
        else
        {
            PreservedConverter.Clear();
            _preservedMode = BindingMode.Default;
            _preservedRelativeSource = null;
            if (!resetInputs)
            {
                return;
            }

            _stringFormatInput = string.Empty;
            _fallbackInput = string.Empty;
            _targetNullInput = string.Empty;
            Children.Clear();
        }

        RaisePropertyChanged(nameof(StringFormatInput));
        RaisePropertyChanged(nameof(FallbackInput));
        RaisePropertyChanged(nameof(TargetNullInput));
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
        if (_property is null)
        {
            error = "Target property is unavailable.";
            return null;
        }

        if (Children.Count == 0)
        {
            error = "MultiBinding requires at least one child binding.";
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

        var bindings = new List<BindingBase>(Children.Count);
        foreach (var child in Children)
        {
            if ((!child.IsModified || !child.IsEditableBinding) && child.OriginalBinding is not null)
            {
                bindings.Add(child.OriginalBinding);
                continue;
            }

            bindings.Add(BuildChildBinding(child));
        }

        var stringFormat = string.IsNullOrEmpty(_stringFormatInput) ? null : _stringFormatInput;
        return new MultiBindingRecipe(
            bindings,
            stringFormat,
            PreservedConverter.KeepPreserved ? PreservedConverter.Converter : null,
            PreservedConverter.KeepPreserved ? PreservedConverter.Parameter : null,
            PreservedConverter.KeepPreserved ? PreservedConverter.Culture : null,
            fallbackValue,
            targetNullValue,
            _preservedMode,
            _preservedRelativeSource);
    }

    public void ClearReferences()
    {
        PreservedConverter.Clear();
        _preservedMode = BindingMode.Default;
        _preservedRelativeSource = null;
        Children.Clear();
    }

    private static BindingBase BuildChildBinding(MultiBindingChildEditorItem child)
    {
        var path = child.Path.Trim();
        switch (child.OriginalBinding)
        {
            case ReflectionBinding origRb:
            {
                var clone = new ReflectionBinding(path)
                {
                    Mode = origRb.Mode,
                    UpdateSourceTrigger = origRb.UpdateSourceTrigger,
                    Delay = origRb.Delay,
                    Converter = origRb.Converter,
                    ConverterParameter = origRb.ConverterParameter,
                    ConverterCulture = origRb.ConverterCulture,
                    StringFormat = origRb.StringFormat,
                    RelativeSource = origRb.RelativeSource,
                    ElementName = origRb.ElementName,
                };

                if (!ReferenceEquals(origRb.Source, AvaloniaProperty.UnsetValue))
                {
                    clone.Source = origRb.Source;
                }

                if (!ReferenceEquals(origRb.FallbackValue, AvaloniaProperty.UnsetValue))
                {
                    clone.FallbackValue = origRb.FallbackValue;
                }

                if (!ReferenceEquals(origRb.TargetNullValue, AvaloniaProperty.UnsetValue))
                {
                    clone.TargetNullValue = origRb.TargetNullValue;
                }

                return clone;
            }
            case CompiledBinding origCb:
            {
                var clone = new ReflectionBinding(path)
                {
                    Mode = origCb.Mode,
                    UpdateSourceTrigger = origCb.UpdateSourceTrigger,
                    Delay = origCb.Delay,
                    Converter = origCb.Converter,
                    ConverterParameter = origCb.ConverterParameter,
                    ConverterCulture = origCb.ConverterCulture,
                    StringFormat = origCb.StringFormat,
                };

                if (!ReferenceEquals(origCb.Source, AvaloniaProperty.UnsetValue))
                {
                    clone.Source = origCb.Source;
                }

                if (!ReferenceEquals(origCb.FallbackValue, AvaloniaProperty.UnsetValue))
                {
                    clone.FallbackValue = origCb.FallbackValue;
                }

                if (!ReferenceEquals(origCb.TargetNullValue, AvaloniaProperty.UnsetValue))
                {
                    clone.TargetNullValue = origCb.TargetNullValue;
                }

                return clone;
            }
            default:
                return new ReflectionBinding(path);
        }
    }

    private MultiBindingChildEditorItem CreateChildEditorItem(int index, BindingBase binding)
    {
        var summary = PropertyExpressionRecipe.FormatBindingBaseSummary(binding);
        return binding switch
        {
            ReflectionBinding rb => new MultiBindingChildEditorItem(
                index,
                binding,
                summary,
                isEditableBinding: true,
                rb.Path,
                RemoveChild),
            CompiledBinding cb => new MultiBindingChildEditorItem(
                index,
                binding,
                summary,
                isEditableBinding: true,
                cb.Path?.ToString() ?? string.Empty,
                RemoveChild),
            _ => new MultiBindingChildEditorItem(
                index,
                binding,
                summary,
                isEditableBinding: false,
                string.Empty,
                RemoveChild),
        };
    }

    private void AddChild()
    {
        _clearValidationError();
        Children.Add(new MultiBindingChildEditorItem(
            Children.Count,
            originalBinding: null,
            originalSummary: string.Empty,
            isEditableBinding: true,
            path: string.Empty,
            RemoveChild));
    }

    private void RemoveChild(MultiBindingChildEditorItem item)
    {
        if (!Children.Remove(item))
        {
            return;
        }

        for (var i = 0; i < Children.Count; i++)
        {
            Children[i].Index = i;
        }
    }
}
