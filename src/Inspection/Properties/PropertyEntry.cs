using System.Collections;
using System.Reflection;
using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Inspection.Properties.Collections;
using OpenDevTools.Avalonia.Inspection.Properties.ValueSource;
using OpenDevTools.Avalonia.Internals;

namespace OpenDevTools.Avalonia.Inspection.Properties;

internal sealed class PropertyEntry : ObservableObject
{
    private static readonly HashSet<Type> LeafTypes =
    [
        typeof(string),
        typeof(decimal),
        typeof(Guid),
        typeof(DateTime),
        typeof(DateTimeOffset),
        typeof(TimeSpan),
        typeof(Uri),
        typeof(Color),
        typeof(Thickness),
        typeof(CornerRadius),
        typeof(Point),
        typeof(Size),
        typeof(Vector),
        typeof(Rect),
        typeof(GridLength),
        typeof(RelativePoint),
        typeof(Cursor),
        typeof(FontFamily),
        typeof(Matrix),
    ];

    private readonly object _owner;
    private readonly PropertyEntryDescriptor _descriptor;
    private readonly PropertyEntryCallbacks _callbacks;

    private object? _value;
    private ISolidColorBrush? _colorPreviewBrush;
    private BindingPriority? _priority;
    private PropertyValueSourceSummary? _valueSourceSummary;
    private string _diagnosticText = string.Empty;
    private bool _isPinned;
    private bool _isFirstInGroup;
    private bool _showGroupHeader;
    private string _groupHeaderText = string.Empty;
    private bool _isActiveDrillIn;
    private bool _isSessionModified;
    private bool _canRevertSessionChange;
    private string? _errorMessage;
    private bool _canMoveUp;
    private bool _canMoveDown;
    private bool _isDragSource;
    private bool _isReorderBlockedByView;

    private RelayCommand? _openEntryCommand;
    private RelayCommand? _inspectKeyCommand;
    private RelayCommand? _inspectValueSourceCommand;
    private RelayCommand? _togglePinCommand;
    private RelayCommand? _clearValueCommand;
    private RelayCommand? _detachBindingCommand;
    private RelayCommand? _updateBindingTargetCommand;
    private RelayCommand? _updateBindingSourceCommand;
    private RelayCommand? _revertSessionChangeCommand;
    private RelayCommand? _copyNameCommand;
    private RelayCommand? _copyValueCommand;
    private RelayCommand? _copyPathCommand;
    private RelayCommand? _copyExpressionCommand;
    private RelayCommand? _removeItemCommand;
    private RelayCommand? _moveUpCommand;
    private RelayCommand? _moveDownCommand;

    public PropertyEntry(object owner, PropertyEntryDescriptor descriptor, PropertyEntryCallbacks callbacks)
    {
        _owner = owner;
        _descriptor = descriptor ?? throw new ArgumentNullException(nameof(descriptor));
        _callbacks = callbacks ?? throw new ArgumentNullException(nameof(callbacks));
        CollectionIndex = descriptor.InitialCollectionIndex;

        RefreshValue();
        SyncSessionModifiedState();
    }

    public object Owner => _owner;

    public PropertyEntryKey Key => _descriptor.Key;

    public PropertyEntryKind Kind => _descriptor.Kind;

    public string Name => _descriptor.Name;

    public string GroupName => _descriptor.GroupName;

    public Type DeclaredType => _descriptor.DeclaredType;

    public Type RuntimeType => _value?.GetType() ?? DeclaredType;

    public Type EffectiveValueType => Nullable.GetUnderlyingType(RuntimeType) ?? RuntimeType;

    public AvaloniaProperty? AvaloniaProperty => _descriptor.AvaloniaProperty;

    public PropertyInfo? PropertyInfo => _descriptor.PropertyInfo;

    public FieldInfo? FieldInfo => _descriptor.FieldInfo;

    public int? CollectionIndex { get; set; }

    public object? DictionaryKey => _descriptor.DictionaryKey;

    public object? CollectionKey => _descriptor.CollectionKey;

    public bool ShowKeyColumn => _descriptor.ShowKeyColumn;

    public bool IsMonospaceKey => _descriptor.IsMonospaceKey;

    public bool HasComplexKey => _descriptor.HasComplexKey;

    public bool CanInspectKey => _callbacks.InspectKeyRequested is not null && HasComplexKey && DictionaryKey is not null;

    public bool IsReadOnly => _descriptor.IsReadOnly;

    public bool IsNonPublic => _descriptor.IsNonPublic;

    public bool IsAttached => _descriptor.IsAttached;

    private object RootTarget => _descriptor.RootTarget ?? _owner;

    private ICollectionAdapter? CollectionAdapter => _descriptor.CollectionAdapter;

    internal int AllocatedCommandCount =>
        (_openEntryCommand is not null ? 1 : 0) +
        (_inspectKeyCommand is not null ? 1 : 0) +
        (_inspectValueSourceCommand is not null ? 1 : 0) +
        (_togglePinCommand is not null ? 1 : 0) +
        (_clearValueCommand is not null ? 1 : 0) +
        (_detachBindingCommand is not null ? 1 : 0) +
        (_updateBindingTargetCommand is not null ? 1 : 0) +
        (_updateBindingSourceCommand is not null ? 1 : 0) +
        (_revertSessionChangeCommand is not null ? 1 : 0) +
        (_copyNameCommand is not null ? 1 : 0) +
        (_copyValueCommand is not null ? 1 : 0) +
        (_copyPathCommand is not null ? 1 : 0) +
        (_copyExpressionCommand is not null ? 1 : 0) +
        (_removeItemCommand is not null ? 1 : 0) +
        (_moveUpCommand is not null ? 1 : 0) +
        (_moveDownCommand is not null ? 1 : 0);

    public object? Value
    {
        get => _value;
        private set
        {
            if (ReferenceEquals(_value, value) || Equals(_value, value))
            {
                return;
            }

            _value = value;
            _colorPreviewBrush = CreateColorPreviewBrush(value);
            RaisePropertyChanged();
            RaisePropertyChanged(nameof(RuntimeType));
            RaisePropertyChanged(nameof(EffectiveValueType));
            RaisePropertyChanged(nameof(TypeName));
            RaisePropertyChanged(nameof(SummaryText));
            RaisePropertyChanged(nameof(CanDrillIn));
            RaisePropertyChanged(nameof(ColorPreviewBrush));
            RaisePropertyChanged(nameof(HasColorPreview));
            _openEntryCommand?.RaiseCanExecuteChanged();
        }
    }

    public BindingPriority? Priority
    {
        get => _priority;
        private set
        {
            if (SetProperty(ref _priority, value))
            {
                RaisePropertyChanged(nameof(PriorityText));
                RaisePropertyChanged(nameof(SourceBadgeText));
                RaisePropertyChanged(nameof(HasSourceBadge));
                RaisePropertyChanged(nameof(IsDefaultSourceChip));
                RaisePropertyChanged(nameof(ShowSourceChip));
                RaisePropertyChanged(nameof(EffectiveSourceChipText));
                RaisePropertyChanged(nameof(HasSourceChipIcon));
                RaisePropertyChanged(nameof(SourceChipIconKind));
                RaisePropertyChanged(nameof(IsInheritedChip));
                RaisePropertyChanged(nameof(IsLocalValue));
                RaisePropertyChanged(nameof(CanClearValue));
                _clearValueCommand?.RaiseCanExecuteChanged();
            }
        }
    }

    public PropertyValueSourceSummary? ValueSourceSummary => _valueSourceSummary;

    public PropertyExpressionKind ExpressionKind => _valueSourceSummary?.ExpressionKind ?? PropertyExpressionKind.None;

    public bool HasActiveExpression => _valueSourceSummary?.HasActiveExpression is true;

    public bool HasBindingError => _valueSourceSummary?.HasBindingError is true;

    public bool IsLocalBinding => _valueSourceSummary?.IsLocalBinding is true;

    public bool IsTemporarilyOverriddenByLocal => _valueSourceSummary?.IsTemporarilyOverriddenByLocal is true;

    public bool CanInspectValueSource =>
        _callbacks.InspectValueSourceRequested is not null &&
        AvaloniaProperty is not null &&
        _owner is AvaloniaObject;

    public bool CanDetachBinding =>
        _owner is AvaloniaObject &&
        AvaloniaProperty is { IsReadOnly: false } &&
        IsLocalBinding &&
        HasActiveExpression;

    public bool CanUpdateBindingTarget =>
        _owner is AvaloniaObject &&
        AvaloniaProperty is not null &&
        ExpressionKind is PropertyExpressionKind.CompiledBinding
            or PropertyExpressionKind.ReflectionBinding
            or PropertyExpressionKind.Binding
            or PropertyExpressionKind.MultiBinding
            or PropertyExpressionKind.IndexerBinding;

    public bool CanUpdateBindingSource =>
        CanUpdateBindingTarget &&
        _valueSourceSummary?.BindingMode is BindingMode.TwoWay or BindingMode.OneWayToSource or BindingMode.Default;

    private string ExpressionCopyText =>
        _valueSourceSummary?.ExpressionXamlText ?? _valueSourceSummary?.ExpressionSummary ?? string.Empty;

    public bool HasExpressionText => !string.IsNullOrEmpty(ExpressionCopyText);

    public string SourceBadgeText => _valueSourceSummary switch
    {
        { HasBindingError: true, ExpressionKind: PropertyExpressionKind.DynamicResource } => "Res !",
        { HasBindingError: true } => "Bind !",
        { ExpressionKind: PropertyExpressionKind.CompiledBinding or PropertyExpressionKind.ReflectionBinding or PropertyExpressionKind.Binding or PropertyExpressionKind.IndexerBinding } => "Bind",
        { ExpressionKind: PropertyExpressionKind.DynamicResource } => "Res",
        { ExpressionKind: PropertyExpressionKind.TemplateBinding } => "Tpl",
        { ExpressionKind: PropertyExpressionKind.MultiBinding } => "Multi",
        { ExpressionKind: PropertyExpressionKind.Observable } => "Obs",
        _ => PriorityText,
    };

    public bool HasSourceBadge =>
        HasActiveExpression ||
        HasBindingError ||
        (!string.IsNullOrEmpty(PriorityText) && _priority != BindingPriority.Unset);

    public bool IsDefaultSourceChip => CanInspectValueSource && !HasSourceBadge;

    public bool ShowSourceChip => HasSourceBadge || CanInspectValueSource;

    public string EffectiveSourceChipText => HasSourceBadge ? SourceBadgeText : "Default";

    public bool HasSourceChipIcon =>
        ExpressionKind != PropertyExpressionKind.None ||
        HasBindingError ||
        _priority == BindingPriority.Inherited ||
        IsTemporarilyOverriddenByLocal;

    public DevIconKind SourceChipIconKind
    {
        get
        {
            if (HasBindingError || IsTemporarilyOverriddenByLocal)
            {
                return DevIconKind.AlertTriangle;
            }

            return ExpressionKind switch
            {
                PropertyExpressionKind.CompiledBinding
                    or PropertyExpressionKind.ReflectionBinding
                    or PropertyExpressionKind.Binding
                    or PropertyExpressionKind.IndexerBinding
                    or PropertyExpressionKind.Observable => DevIconKind.Link,
                PropertyExpressionKind.DynamicResource => DevIconKind.Diamond,
                PropertyExpressionKind.TemplateBinding => DevIconKind.Layers,
                PropertyExpressionKind.MultiBinding => DevIconKind.Braces,
                _ when _priority == BindingPriority.Inherited => DevIconKind.CornerLeftUp,
                _ => DevIconKind.Link,
            };
        }
    }

    public bool IsBindingChip =>
        ExpressionKind is PropertyExpressionKind.CompiledBinding
            or PropertyExpressionKind.ReflectionBinding
            or PropertyExpressionKind.Binding
            or PropertyExpressionKind.MultiBinding
            or PropertyExpressionKind.IndexerBinding;

    public bool IsCompiledBindingChip => ExpressionKind == PropertyExpressionKind.CompiledBinding;

    public bool IsResourceChip => ExpressionKind == PropertyExpressionKind.DynamicResource;

    public bool IsTemplateBindingChip => ExpressionKind == PropertyExpressionKind.TemplateBinding;

    public bool IsObservableChip => ExpressionKind == PropertyExpressionKind.Observable;

    public bool IsInheritedChip => !HasActiveExpression && _priority == BindingPriority.Inherited;

    public bool IsErrorChip => HasBindingError;

    public bool IsOverrideChip => IsTemporarilyOverriddenByLocal && !HasBindingError;

    public string PriorityText => _priority switch
    {
        BindingPriority.LocalValue => "Local",
        BindingPriority.Style => "Style",
        BindingPriority.StyleTrigger => "Trigger",
        BindingPriority.Template => "Template",
        BindingPriority.Animation => "Anim",
        BindingPriority.Inherited => "Inherit",
        BindingPriority.Unset => "Unset",
        { } p => p.ToString(),
        null => Kind switch
        {
            PropertyEntryKind.ClrProperty when IsNonPublic => "Priv",
            PropertyEntryKind.ClrField => "Field",
            _ => string.Empty,
        },
    };

    public string DiagnosticText
    {
        get => _diagnosticText;
        private set => SetProperty(ref _diagnosticText, value);
    }

    public bool IsUnset =>
        AvaloniaProperty is { IsDirect: false } &&
        _priority == BindingPriority.Unset &&
        !HasActiveExpression;

    public bool IsLocalValue => _priority == BindingPriority.LocalValue;

    public bool IsSessionModified
    {
        get => _isSessionModified;
        private set => SetProperty(ref _isSessionModified, value);
    }

    public bool CanRevertSessionChange
    {
        get => _canRevertSessionChange;
        private set
        {
            if (SetProperty(ref _canRevertSessionChange, value))
            {
                _revertSessionChangeCommand?.RaiseCanExecuteChanged();
            }
        }
    }

    public double LabelOpacity => IsUnset ? 0.65 : 1.0;

    public bool IsPinned
    {
        get => _isPinned;
        set
        {
            if (SetProperty(ref _isPinned, value))
            {
                RaisePropertyChanged(nameof(PinIconKind));
                RaisePropertyChanged(nameof(PinToolTip));
            }
        }
    }

    public DevIconKind PinIconKind => _isPinned ? DevIconKind.PinOff : DevIconKind.Pin;

    public string PinToolTip => _isPinned ? "Unpin property" : "Pin property to top";

    public bool IsFirstInGroup
    {
        get => _isFirstInGroup;
        set => SetProperty(ref _isFirstInGroup, value);
    }

    public bool ShowGroupHeader
    {
        get => _showGroupHeader;
        set => SetProperty(ref _showGroupHeader, value);
    }

    public bool IsFirstVisibleGroup
    {
        get;
        set => SetProperty(ref field, value);
    }

    public bool IsAlternateRow
    {
        get;
        set => SetProperty(ref field, value);
    }

    public string GroupHeaderText
    {
        get => _groupHeaderText;
        set => SetProperty(ref _groupHeaderText, value);
    }

    public bool IsActiveDrillIn
    {
        get => _isActiveDrillIn;
        set => SetProperty(ref _isActiveDrillIn, value);
    }

    public string? ErrorMessage
    {
        get => _errorMessage;
        private set
        {
            if (SetProperty(ref _errorMessage, value))
            {
                RaisePropertyChanged(nameof(HasError));
            }
        }
    }

    public bool HasError => !string.IsNullOrEmpty(_errorMessage);

    public bool CanClearValue =>
        _owner is AvaloniaObject &&
        AvaloniaProperty is { IsReadOnly: false, IsDirect: false } &&
        (_priority == BindingPriority.LocalValue ||
         IsLocalBinding ||
         _valueSourceSummary?.IsOverriddenCurrentValue is true);

    public bool CanDrillIn =>
        Kind != PropertyEntryKind.InterfaceInfo &&
        _value is not null &&
        !IsLeafValueType(_value.GetType());

    public bool CanRemove => _callbacks.RemoveRequested is not null;

    public bool CanMoveUp
    {
        get => _canMoveUp && !_isReorderBlockedByView && _callbacks.MoveRequested is not null && !IsReadOnly;
        set
        {
            if (SetProperty(ref _canMoveUp, value))
            {
                _moveUpCommand?.RaiseCanExecuteChanged();
            }
        }
    }

    public bool CanMoveDown
    {
        get => _canMoveDown && !_isReorderBlockedByView && _callbacks.MoveRequested is not null && !IsReadOnly;
        set
        {
            if (SetProperty(ref _canMoveDown, value))
            {
                _moveDownCommand?.RaiseCanExecuteChanged();
            }
        }
    }

    public bool IsReorderBlockedByView
    {
        get => _isReorderBlockedByView;
        set
        {
            if (SetProperty(ref _isReorderBlockedByView, value))
            {
                RaisePropertyChanged(nameof(CanMoveUp));
                RaisePropertyChanged(nameof(CanMoveDown));
                RaisePropertyChanged(nameof(MoveUpToolTip));
                RaisePropertyChanged(nameof(MoveDownToolTip));
                RaisePropertyChanged(nameof(DragHandleToolTip));
                _moveUpCommand?.RaiseCanExecuteChanged();
                _moveDownCommand?.RaiseCanExecuteChanged();
            }
        }
    }

    public string MoveUpToolTip => _isReorderBlockedByView ? "Clear sort or filter to reorder" : "Move up";

    public string MoveDownToolTip => _isReorderBlockedByView ? "Clear sort or filter to reorder" : "Move down";

    public string DragHandleToolTip => _isReorderBlockedByView ? "Clear sort or filter to reorder" : "Drag to reorder";

    public bool IsReorderable => _callbacks.MoveRequested is not null && !IsReadOnly;

    public bool CanPin => Kind is not (PropertyEntryKind.CollectionItem or PropertyEntryKind.DictionaryEntry);

    public bool IsDragSource
    {
        get => _isDragSource;
        set => SetProperty(ref _isDragSource, value);
    }

    public string TypeName => FormatTypeName(RuntimeType);

    public ISolidColorBrush? ColorPreviewBrush => _colorPreviewBrush;

    public bool HasColorPreview => _colorPreviewBrush is not null;

    internal static ISolidColorBrush? CreateColorPreviewBrush(object? value)
    {
        return value switch
        {
            Color color => new SolidColorBrush(color),
            ISolidColorBrush solid => new SolidColorBrush(solid.Color, solid.Opacity),
            _ => null,
        };
    }

    public string SummaryText
    {
        get
        {
            if (Kind == PropertyEntryKind.InterfaceInfo)
            {
                return _descriptor.StaticInterfaceName ?? string.Empty;
            }

            if (_errorMessage is not null && _value is null)
            {
                return $"<error: {_errorMessage}>";
            }

            return FormatValueSummary(_value);
        }
    }

    public string ValueToolTip
    {
        get
        {
            if (!string.IsNullOrEmpty(_diagnosticText))
            {
                return $"{SummaryText}\n{TypeName} — {_diagnosticText}";
            }

            return $"{SummaryText}\n{TypeName}";
        }
    }

    public string SearchText => _valueSourceSummary is { } s && (s.HasActiveExpression || s.HasBindingError)
        ? $"{Name} {TypeName} {SummaryText} {GroupName} {SourceBadgeText} {s.ExpressionSummary} {s.ExpressionXamlText} {s.ErrorMessage}"
        : $"{Name} {TypeName} {SummaryText} {GroupName}";

    public RelayCommand OpenEntryCommand =>
        _openEntryCommand ??= new RelayCommand(() => _callbacks.OpenRequested(this), () => CanDrillIn);

    public RelayCommand InspectKeyCommand =>
        _inspectKeyCommand ??= new RelayCommand(() => _callbacks.InspectKeyRequested?.Invoke(this), () => CanInspectKey);

    public RelayCommand InspectValueSourceCommand =>
        _inspectValueSourceCommand ??= new RelayCommand(() => _callbacks.InspectValueSourceRequested?.Invoke(this), () => CanInspectValueSource);

    public ICommand TogglePinCommand =>
        _togglePinCommand ??= new RelayCommand(() => _callbacks.TogglePinRequested(this));

    public RelayCommand ClearValueCommand =>
        _clearValueCommand ??= new RelayCommand(ClearValue, () => CanClearValue);

    public RelayCommand DetachBindingCommand =>
        _detachBindingCommand ??= new RelayCommand(() => DetachBinding(keepCurrentValue: true), () => CanDetachBinding);

    public RelayCommand UpdateBindingTargetCommand =>
        _updateBindingTargetCommand ??= new RelayCommand(UpdateBindingTarget, () => CanUpdateBindingTarget);

    public RelayCommand UpdateBindingSourceCommand =>
        _updateBindingSourceCommand ??= new RelayCommand(UpdateBindingSource, () => CanUpdateBindingSource);

    public RelayCommand RevertSessionChangeCommand =>
        _revertSessionChangeCommand ??= new RelayCommand(RevertSessionChange, () => CanRevertSessionChange);

    public ICommand CopyNameCommand =>
        _copyNameCommand ??= new RelayCommand(() => _callbacks.CopyTextRequested?.Invoke(Name));

    public ICommand CopyValueCommand =>
        _copyValueCommand ??= new RelayCommand(() => _callbacks.CopyTextRequested?.Invoke(SummaryText));

    public ICommand CopyPathCommand =>
        _copyPathCommand ??= new RelayCommand(() => _callbacks.CopyTextRequested?.Invoke(GetCanonicalPath()));

    public RelayCommand CopyExpressionCommand =>
        _copyExpressionCommand ??= new RelayCommand(() => _callbacks.CopyTextRequested?.Invoke(ExpressionCopyText), () => HasExpressionText);

    public RelayCommand RemoveItemCommand =>
        _removeItemCommand ??= new RelayCommand(() => _callbacks.RemoveRequested?.Invoke(this), () => CanRemove);

    public RelayCommand MoveUpCommand =>
        _moveUpCommand ??= new RelayCommand(() => _callbacks.MoveRequested?.Invoke(this, -1), () => CanMoveUp);

    public RelayCommand MoveDownCommand =>
        _moveDownCommand ??= new RelayCommand(() => _callbacks.MoveRequested?.Invoke(this, 1), () => CanMoveDown);

    public string GetCanonicalPath()
    {
        return _callbacks.PathBuilder(this);
    }

    public string GetPathToken()
    {
        return Kind switch
        {
            PropertyEntryKind.Attached when AvaloniaProperty is { } ap => $"[{ap.OwnerType.Name}.{ap.Name}]",
            PropertyEntryKind.CollectionItem when CollectionKey is int[] => Name,
            PropertyEntryKind.CollectionItem when CollectionIndex is { } idx => $"[{idx}]",
            PropertyEntryKind.DictionaryEntry when DictionaryKey is { } key => PropertyPathResolver.FormatDictionaryKeyToken(key),
            _ => Name,
        };
    }

    public PropertyPathSegment ToPathSegment()
    {
        return Kind switch
        {
            PropertyEntryKind.Attached when AvaloniaProperty is { } ap =>
                new PropertyPathSegment(
                    PropertyPathSegmentKind.AttachedProperty,
                    $"[{ap.OwnerType.Name}.{ap.Name}]",
                    $"[{ap.OwnerType.Name}.{ap.Name}]",
                    AttachedProperty: ap),
            PropertyEntryKind.CollectionItem when CollectionKey is int[] coords =>
                new PropertyPathSegment(PropertyPathSegmentKind.Index, Name, Name, coords),
            PropertyEntryKind.CollectionItem when CollectionIndex is { } idx =>
                new PropertyPathSegment(PropertyPathSegmentKind.Index, $"[{idx}]", $"[{idx}]", idx),
            PropertyEntryKind.DictionaryEntry when DictionaryKey != null =>
                new PropertyPathSegment(
                    PropertyPathSegmentKind.DictionaryKey,
                    $"[{Name}]",
                    PropertyPathResolver.FormatDictionaryKeyToken(DictionaryKey),
                    DictionaryKey),
            _ => new PropertyPathSegment(PropertyPathSegmentKind.Property, Name, Name),
        };
    }

    public void RefreshValue()
    {
        if (Kind == PropertyEntryKind.InterfaceInfo)
        {
            return;
        }

        try
        {
            object? nextValue = null;
            BindingPriority? nextPriority = null;
            PropertyValueSourceSummary? nextSummary = null;
            var nextDiagnostic = string.Empty;

            if (AvaloniaProperty is { } ap && _owner is AvaloniaObject ao)
            {
                nextSummary = AvaloniaInternals.GetPropertyValueSourceSnapshot(ao, ap, out nextValue, out nextDiagnostic);
                nextPriority = nextSummary.Priority;
            }
            else if (PropertyInfo is { } propInfo)
            {
                nextValue = propInfo.GetValue(_owner);
            }
            else if (FieldInfo is { } fieldInfo)
            {
                nextValue = fieldInfo.GetValue(_owner);
            }
            else if (_descriptor.HasSnapshotValue)
            {
                nextValue = _descriptor.SnapshotValue;
            }
            else if (Kind == PropertyEntryKind.CollectionItem && CollectionAdapter is { } colAdapter)
            {
                var lookupKey = CollectionKey is int[] coords ? coords : (object?)CollectionIndex ?? CollectionKey;
                if (lookupKey is not null && colAdapter.TryGetValue(lookupKey, out var itemValue))
                {
                    nextValue = itemValue;
                }
            }
            else if (Kind == PropertyEntryKind.DictionaryEntry && DictionaryKey is { } dictKey && CollectionAdapter is { } dictAdapter)
            {
                if (dictAdapter.TryGetValue(dictKey, out var dictValue))
                {
                    nextValue = dictValue;
                }
            }

            if (ReferenceEquals(nextValue, AvaloniaProperty.UnsetValue))
            {
                nextValue = null;
            }

            Value = nextValue;
            Priority = nextPriority;
            UpdateValueSourceSummary(nextSummary);
            DiagnosticText = nextDiagnostic;
            ErrorMessage = null;
            RaisePropertyChanged(nameof(SummaryText));
            RaisePropertyChanged(nameof(ValueToolTip));
            RaisePropertyChanged(nameof(IsUnset));
            RaisePropertyChanged(nameof(LabelOpacity));
        }
        catch (Exception ex)
        {
            ErrorMessage = (ex.InnerException ?? ex).Message;
            RaisePropertyChanged(nameof(SummaryText));
            RaisePropertyChanged(nameof(ValueToolTip));
        }
    }

    public bool TrySetValue(object? newValue, out string? error)
    {
        error = null;
        if (IsReadOnly)
        {
            error = $"'{Name}' is read-only.";
            ErrorMessage = error;
            return false;
        }

        var oldValue = _value;
        var oldPriority = _priority;
        var hadLocalValue = AvaloniaProperty is { IsDirect: false } && _priority == BindingPriority.LocalValue;
        var oldExpression = AvaloniaProperty is { } exprAp && _owner is AvaloniaObject exprAo
            ? AvaloniaInternals.CaptureLocalExpressionSnapshot(exprAo, exprAp, includeOverridden: false)
            : null;
        try
        {
            if (AvaloniaProperty is { } ap && _owner is AvaloniaObject ao)
            {
                ao.SetValue(ap, newValue);
            }
            else if (PropertyInfo is { } propInfo)
            {
                propInfo.SetValue(_owner, newValue);
            }
            else if (FieldInfo is { } fieldInfo)
            {
                fieldInfo.SetValue(_owner, newValue);
            }
            else if (Kind == PropertyEntryKind.CollectionItem &&
                     CollectionAdapter is { } colAdapter)
            {
                var targetKey = CollectionKey is int[] coords ? coords : (object?)CollectionIndex;
                if (targetKey is null || !colAdapter.TrySetValue(targetKey, newValue, out error))
                {
                    error ??= $"'{Name}' cannot be modified.";
                    ErrorMessage = error;
                    return false;
                }
            }
            else if (Kind == PropertyEntryKind.DictionaryEntry &&
                     DictionaryKey is { } dictKey &&
                     CollectionAdapter is { } dictAdapter)
            {
                if (!dictAdapter.TrySetValue(dictKey, newValue, out error))
                {
                    ErrorMessage = error;
                    return false;
                }
            }
            else
            {
                error = $"'{Name}' cannot be modified.";
                ErrorMessage = error;
                return false;
            }

            ErrorMessage = null;
            RefreshValue();
            RecordMutation(
                oldValue,
                oldPriority,
                hadLocalValue,
                PropertyMutationKind.SetValue,
                AvaloniaProperty,
                PropertyInfo,
                FieldInfo,
                oldExpression: oldExpression,
                newExpression: null);
            SyncSessionModifiedState();
            _callbacks.OnValueSourceMutated?.Invoke();
            return true;
        }
        catch (Exception ex)
        {
            error = (ex.InnerException ?? ex).Message;
            ErrorMessage = error;
            return false;
        }
    }

    public void ClearValue()
    {
        if (!CanClearValue || AvaloniaProperty is not { } ap || _owner is not AvaloniaObject ao)
        {
            return;
        }

        var oldValue = _value;
        var oldPriority = _priority;
        var hadLocalValue = !ap.IsDirect && _priority == BindingPriority.LocalValue;
        var oldExpression = AvaloniaInternals.CaptureLocalExpressionSnapshot(ao, ap, includeOverridden: true);
        try
        {
            AvaloniaInternals.ClearValueAndDetachLocalBindings(ao, ap);
            ErrorMessage = null;
            RefreshValue();
            RecordMutation(
                oldValue,
                oldPriority,
                hadLocalValue,
                PropertyMutationKind.ClearValue,
                ap,
                oldExpression: oldExpression,
                newExpression: null);
            SyncSessionModifiedState();
            _callbacks.OnValueSourceMutated?.Invoke();
        }
        catch (Exception ex)
        {
            ErrorMessage = (ex.InnerException ?? ex).Message;
        }
    }

    public string BuildSourceChipToolTip()
    {
        if (IsDefaultSourceChip)
        {
            return "Default value — click to inspect source or bind expression";
        }

        if (_valueSourceSummary is not { } summary)
        {
            return PriorityText;
        }

        var lines = new List<string>(4);
        var sourceLabel = _priority switch
        {
            BindingPriority.LocalValue => "Local value",
            BindingPriority.Style => "Style",
            BindingPriority.StyleTrigger => "Style trigger",
            BindingPriority.Template => "Template",
            BindingPriority.Animation => "Animation",
            BindingPriority.Inherited => "Inherited",
            BindingPriority.Unset => "Unset",
            _ => PriorityText,
        };

        if (summary.HasActiveExpression)
        {
            var kindLabel = summary.ExpressionKind switch
            {
                PropertyExpressionKind.CompiledBinding => "CompiledBinding",
                PropertyExpressionKind.ReflectionBinding => "ReflectionBinding",
                PropertyExpressionKind.DynamicResource => "DynamicResource",
                PropertyExpressionKind.TemplateBinding => "TemplateBinding",
                PropertyExpressionKind.MultiBinding => "MultiBinding",
                PropertyExpressionKind.IndexerBinding => "IndexerBinding",
                PropertyExpressionKind.Observable => "Observable",
                _ => "Binding",
            };
            lines.Add($"{kindLabel} ({sourceLabel})");
            if (!string.IsNullOrEmpty(summary.ExpressionXamlText))
            {
                lines.Add(summary.ExpressionXamlText);
            }
            else if (!string.IsNullOrEmpty(summary.ExpressionSummary))
            {
                lines.Add(summary.ExpressionSummary);
            }
        }
        else
        {
            lines.Add(sourceLabel);
        }

        if (summary.Priority == BindingPriority.Inherited &&
            AvaloniaProperty is { } ap &&
            _owner is AvaloniaObject ao &&
            AvaloniaInternals.FindInheritanceOrigin(ao, ap) is { } origin)
        {
            var originText = origin.ExpressionSummary is { Length: > 0 } exprSummary
                ? $"From: {origin.ElementLabel} ({exprSummary})"
                : $"From: {origin.ElementLabel}";
            lines.Add(originText);
        }

        if (summary.IsTemporarilyOverriddenByLocal)
        {
            lines.Add("Warning: Temporarily overridden by a local value");
        }

        if (summary.HasBindingError && !string.IsNullOrEmpty(summary.ErrorMessage))
        {
            lines.Add($"Error: {summary.ErrorMessage}");
        }

        if (CanInspectValueSource)
        {
            lines.Add("Click to inspect value source");
        }

        return string.Join('\n', lines);
    }

    public bool TryApplyExpression(PropertyExpressionRecipe recipe, out string? error)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        if (IsReadOnly)
        {
            error = $"'{Name}' is read-only.";
            ErrorMessage = error;
            return false;
        }

        if (AvaloniaProperty is not { } ap || _owner is not AvaloniaObject ao)
        {
            error = $"'{Name}' does not support Avalonia expressions.";
            ErrorMessage = error;
            return false;
        }

        var oldValue = _value;
        var oldPriority = _priority;
        var hadLocalValue = !ap.IsDirect && _priority == BindingPriority.LocalValue;
        var oldExpression = AvaloniaInternals.CaptureLocalExpressionSnapshot(ao, ap, includeOverridden: true);
        try
        {
            if (!AvaloniaInternals.TryApplyExpression(ao, ap, recipe, out error))
            {
                ErrorMessage = error;
                return false;
            }

            ErrorMessage = null;
            RefreshValue();
            var newExpression = PropertyExpressionSnapshot.FromRecipe(ao, ap, recipe);
            RecordMutation(
                oldValue,
                oldPriority,
                hadLocalValue,
                PropertyMutationKind.SetExpression,
                ap,
                oldExpression: oldExpression,
                newExpression: newExpression);
            SyncSessionModifiedState();
            _callbacks.OnValueSourceMutated?.Invoke();
            return true;
        }
        catch (Exception ex)
        {
            error = (ex.InnerException ?? ex).Message;
            ErrorMessage = error;
            return false;
        }
    }

    public bool TryRestoreBindingTarget()
    {
        if (AvaloniaProperty is not { } ap || _owner is not AvaloniaObject ao)
        {
            return false;
        }

        var wasOverridden = IsTemporarilyOverriddenByLocal;
        var oldValue = _value;
        var oldPriority = _priority;
        var hadLocalValue = !ap.IsDirect && _priority == BindingPriority.LocalValue;
        try
        {
            if (!AvaloniaInternals.TryUpdateBindingTarget(ao, ap))
            {
                return false;
            }

            ErrorMessage = null;
            RefreshValue();
            if (wasOverridden)
            {
                var restoredExpression = AvaloniaInternals.CaptureLocalExpressionSnapshot(ao, ap, includeOverridden: false);
                RecordMutation(
                    oldValue,
                    oldPriority,
                    hadLocalValue,
                    restoredExpression is not null ? PropertyMutationKind.SetExpression : PropertyMutationKind.ClearValue,
                    ap,
                    newExpression: restoredExpression);
                SyncSessionModifiedState();
            }

            _callbacks.OnValueSourceMutated?.Invoke();
            return true;
        }
        catch (Exception ex)
        {
            ErrorMessage = (ex.InnerException ?? ex).Message;
            return false;
        }
    }

    internal bool ClearLocalValuePreservingExpressions()
    {
        if (AvaloniaProperty is not { IsReadOnly: false, IsDirect: false } ap || _owner is not AvaloniaObject ao)
        {
            return false;
        }

        var oldValue = _value;
        var oldPriority = _priority;
        var hadLocalValue = _priority == BindingPriority.LocalValue;
        try
        {
            ao.ClearValue(ap);
            ErrorMessage = null;
            RefreshValue();
            var restoredExpression = AvaloniaInternals.CaptureLocalExpressionSnapshot(ao, ap, includeOverridden: false);
            RecordMutation(
                oldValue,
                oldPriority,
                hadLocalValue,
                restoredExpression is not null ? PropertyMutationKind.SetExpression : PropertyMutationKind.ClearValue,
                ap,
                newExpression: restoredExpression);
            SyncSessionModifiedState();
            _callbacks.OnValueSourceMutated?.Invoke();
            return true;
        }
        catch (Exception ex)
        {
            ErrorMessage = (ex.InnerException ?? ex).Message;
            return false;
        }
    }

    public void DetachBinding(bool keepCurrentValue = true)
    {
        if (!CanDetachBinding || AvaloniaProperty is not { } ap || _owner is not AvaloniaObject ao)
        {
            return;
        }

        var oldValue = _value;
        var oldPriority = _priority;
        var hadLocalValue = !ap.IsDirect && _priority == BindingPriority.LocalValue;
        var oldExpression = AvaloniaInternals.CaptureLocalExpressionSnapshot(ao, ap, includeOverridden: true);
        try
        {
            AvaloniaInternals.DetachLocalExpression(ao, ap, keepCurrentValue);
            ErrorMessage = null;
            RefreshValue();
            RecordMutation(
                oldValue,
                oldPriority,
                hadLocalValue,
                keepCurrentValue ? PropertyMutationKind.DetachExpression : PropertyMutationKind.ClearValue,
                ap,
                oldExpression: oldExpression,
                newExpression: null);
            SyncSessionModifiedState();
            _callbacks.OnValueSourceMutated?.Invoke();
        }
        catch (Exception ex)
        {
            ErrorMessage = (ex.InnerException ?? ex).Message;
        }
    }

    private void RecordMutation(
        object? oldValue,
        BindingPriority? oldPriority,
        bool hadLocalValue,
        PropertyMutationKind mutationKind,
        AvaloniaProperty? avaloniaProperty,
        PropertyInfo? clrProperty = null,
        FieldInfo? clrField = null,
        PropertyExpressionSnapshot? oldExpression = null,
        PropertyExpressionSnapshot? newExpression = null)
    {
        _callbacks.MutationRecorder.RecordMutation(
            new PropertyMutationRecord(
                _owner,
                GetCanonicalPath(),
                Name,
                avaloniaProperty,
                oldValue,
                _value,
                DateTimeOffset.Now,
                RootTarget: RootTarget,
                EntryKind: Kind,
                MutationKind: mutationKind,
                OldPriority: oldPriority,
                HadLocalValue: hadLocalValue,
                ClrProperty: clrProperty,
                ClrField: clrField,
                IsAttached: IsAttached,
                OldExpression: oldExpression,
                NewExpression: newExpression,
                DictionaryKey: DictionaryKey,
                ResourceOwnerLabel: _descriptor.ResourceOwnerLabel,
                ResourceThemeVariant: _descriptor.ResourceThemeVariant));
    }

    private void UpdateBindingTarget()
    {
        if (!CanUpdateBindingTarget || AvaloniaProperty is not { } ap || _owner is not AvaloniaObject ao)
        {
            return;
        }

        var wasOverridden = IsTemporarilyOverriddenByLocal;
        var oldValue = _value;
        var oldPriority = _priority;
        var hadLocalValue = !ap.IsDirect && _priority == BindingPriority.LocalValue;
        try
        {
            if (AvaloniaInternals.TryUpdateBindingTarget(ao, ap))
            {
                ErrorMessage = null;
                RefreshValue();
                if (wasOverridden)
                {
                    var restoredExpression = AvaloniaInternals.CaptureLocalExpressionSnapshot(ao, ap, includeOverridden: false);
                    RecordMutation(
                        oldValue,
                        oldPriority,
                        hadLocalValue,
                        restoredExpression is not null ? PropertyMutationKind.SetExpression : PropertyMutationKind.ClearValue,
                        ap,
                        newExpression: restoredExpression);
                    SyncSessionModifiedState();
                }

                _callbacks.OnValueSourceMutated?.Invoke();
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = (ex.InnerException ?? ex).Message;
        }
    }

    private void UpdateBindingSource()
    {
        if (!CanUpdateBindingSource || AvaloniaProperty is not { } ap || _owner is not AvaloniaObject ao)
        {
            return;
        }

        try
        {
            if (AvaloniaInternals.TryUpdateBindingSource(ao, ap))
            {
                ErrorMessage = null;
                RefreshValue();
                _callbacks.OnValueSourceMutated?.Invoke();
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = (ex.InnerException ?? ex).Message;
        }
    }

    private void UpdateValueSourceSummary(PropertyValueSourceSummary? nextSummary)
    {
        if (_valueSourceSummary == nextSummary)
        {
            return;
        }

        _valueSourceSummary = nextSummary;
        RaisePropertyChanged(nameof(ValueSourceSummary));
        RaisePropertyChanged(nameof(ExpressionKind));
        RaisePropertyChanged(nameof(HasActiveExpression));
        RaisePropertyChanged(nameof(HasBindingError));
        RaisePropertyChanged(nameof(IsLocalBinding));
        RaisePropertyChanged(nameof(IsTemporarilyOverriddenByLocal));
        RaisePropertyChanged(nameof(CanInspectValueSource));
        RaisePropertyChanged(nameof(CanDetachBinding));
        RaisePropertyChanged(nameof(CanUpdateBindingTarget));
        RaisePropertyChanged(nameof(CanUpdateBindingSource));
        RaisePropertyChanged(nameof(HasExpressionText));
        RaisePropertyChanged(nameof(SourceBadgeText));
        RaisePropertyChanged(nameof(HasSourceBadge));
        RaisePropertyChanged(nameof(IsDefaultSourceChip));
        RaisePropertyChanged(nameof(ShowSourceChip));
        RaisePropertyChanged(nameof(EffectiveSourceChipText));
        RaisePropertyChanged(nameof(HasSourceChipIcon));
        RaisePropertyChanged(nameof(SourceChipIconKind));
        RaisePropertyChanged(nameof(IsBindingChip));
        RaisePropertyChanged(nameof(IsCompiledBindingChip));
        RaisePropertyChanged(nameof(IsResourceChip));
        RaisePropertyChanged(nameof(IsTemplateBindingChip));
        RaisePropertyChanged(nameof(IsObservableChip));
        RaisePropertyChanged(nameof(IsInheritedChip));
        RaisePropertyChanged(nameof(IsErrorChip));
        RaisePropertyChanged(nameof(IsOverrideChip));
        RaisePropertyChanged(nameof(IsUnset));
        RaisePropertyChanged(nameof(LabelOpacity));
        RaisePropertyChanged(nameof(CanClearValue));
        RaisePropertyChanged(nameof(SearchText));
        _clearValueCommand?.RaiseCanExecuteChanged();
        _inspectValueSourceCommand?.RaiseCanExecuteChanged();
        _copyExpressionCommand?.RaiseCanExecuteChanged();
        _updateBindingTargetCommand?.RaiseCanExecuteChanged();
        _updateBindingSourceCommand?.RaiseCanExecuteChanged();
        _detachBindingCommand?.RaiseCanExecuteChanged();
    }

    public void RevertSessionChange()
    {
        if (_callbacks.MutationRecorder.RevertProperty(_owner, AvaloniaProperty, Kind, Name))
        {
            ErrorMessage = null;
            RefreshValue();
            _callbacks.OnValueSourceMutated?.Invoke();
        }

        SyncSessionModifiedState();
    }

    internal void SyncSessionModifiedState()
    {
        IsSessionModified = _callbacks.MutationRecorder.IsModified(_owner, AvaloniaProperty, Kind, Name);
        CanRevertSessionChange = _callbacks.MutationRecorder.CanRevertProperty(_owner, AvaloniaProperty, Kind, Name);
    }

    public static bool IsLeafValueType(Type type)
    {
        var effective = Nullable.GetUnderlyingType(type) ?? type;
        return effective.IsPrimitive ||
            effective.IsEnum ||
            LeafTypes.Contains(effective) ||
            typeof(Type).IsAssignableFrom(effective);
    }

    public static string FormatTypeName(Type type)
    {
        var nullable = Nullable.GetUnderlyingType(type);
        if (nullable is not null)
        {
            return $"{FormatTypeName(nullable)}?";
        }

        if (!type.IsGenericType)
        {
            return type.Name;
        }

        var tickIdx = type.Name.IndexOf('`');
        var baseName = tickIdx > 0 ? type.Name[..tickIdx] : type.Name;
        var args = string.Join(", ", type.GetGenericArguments().Select(FormatTypeName));
        return $"{baseName}<{args}>";
    }

    public static string FormatValueSummary(object? value)
    {
        return value switch
        {
            null => "(null)",
            string s => s.Length == 0 ? "\"\"" : s,
            double d when double.IsNaN(d) => "Auto (NaN)",
            double d => d.ToString("0.###", CultureInfo.InvariantCulture),
            float f when float.IsNaN(f) => "Auto (NaN)",
            float f => f.ToString("0.###", CultureInfo.InvariantCulture),
            ICollection collection => $"[{collection.Count} items]",
            SolidColorBrush brush => $"{brush.Color} ({brush.Opacity:0.##})",
            Type type => FormatTypeName(type),
            _ => value.ToString() ?? value.GetType().Name,
        };
    }
}
