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
    private readonly object _rootTarget;
    private readonly Func<PropertyEntry, string> _pathBuilder;
    private readonly IPropertyMutationRecorder _mutationRecorder;
    private readonly Action<PropertyEntry>? _removeRequested;
    private readonly Action<PropertyEntry, int>? _moveRequested;
    private readonly Action<PropertyEntry>? _inspectKeyRequested;
    private readonly Action<PropertyEntry>? _inspectValueSourceRequested;
    private readonly Action? _onValueSourceMutated;
    private readonly ICollectionAdapter? _collectionAdapter;
    private readonly string? _staticInterfaceName;
    private readonly bool _hasSnapshotValue;
    private readonly object? _snapshotValue;
    private readonly string? _resourceOwnerLabel;
    private readonly ThemeVariant? _resourceThemeVariant;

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

    public PropertyEntry(
        object owner,
        PropertyEntryKey key,
        PropertyEntryKind kind,
        string name,
        string groupName,
        Type declaredType,
        bool isReadOnly,
        bool isNonPublic,
        bool isAttached,
        Func<PropertyEntry, string> pathBuilder,
        IPropertyMutationRecorder mutationRecorder,
        Action<PropertyEntry> openRequested,
        Action<PropertyEntry> togglePinRequested,
        Action<PropertyEntry>? removeRequested = null,
        Action<PropertyEntry, int>? moveRequested = null,
        Action<string>? copyTextRequested = null,
        AvaloniaProperty? avaloniaProperty = null,
        PropertyInfo? propertyInfo = null,
        FieldInfo? fieldInfo = null,
        int? collectionIndex = null,
        object? dictionaryKey = null,
        string? staticInterfaceName = null,
        object? rootTarget = null,
        bool hasSnapshotValue = false,
        object? snapshotValue = null,
        ICollectionAdapter? collectionAdapter = null,
        object? collectionKey = null,
        bool showKeyColumn = true,
        bool isMonospaceKey = false,
        bool hasComplexKey = false,
        Action<PropertyEntry>? inspectKeyRequested = null,
        Action<PropertyEntry>? inspectValueSourceRequested = null,
        Action? onValueSourceMutated = null,
        string? resourceOwnerLabel = null,
        ThemeVariant? resourceThemeVariant = null)
    {
        _owner = owner;
        _rootTarget = rootTarget ?? owner;
        _pathBuilder = pathBuilder;
        _mutationRecorder = mutationRecorder;
        _removeRequested = removeRequested;
        _moveRequested = moveRequested;
        _inspectKeyRequested = inspectKeyRequested;
        _inspectValueSourceRequested = inspectValueSourceRequested;
        _onValueSourceMutated = onValueSourceMutated;
        _collectionAdapter = collectionAdapter;
        _staticInterfaceName = staticInterfaceName;
        _hasSnapshotValue = hasSnapshotValue;
        _snapshotValue = snapshotValue;
        _resourceOwnerLabel = resourceOwnerLabel;
        _resourceThemeVariant = resourceThemeVariant;

        Key = key;
        Kind = kind;
        Name = name;
        GroupName = groupName;
        DeclaredType = declaredType;
        IsReadOnly = isReadOnly;
        IsNonPublic = isNonPublic;
        IsAttached = isAttached;
        AvaloniaProperty = avaloniaProperty;
        PropertyInfo = propertyInfo;
        FieldInfo = fieldInfo;
        CollectionIndex = collectionIndex;
        DictionaryKey = dictionaryKey;
        CollectionKey = collectionKey;
        ShowKeyColumn = showKeyColumn;
        IsMonospaceKey = isMonospaceKey;
        HasComplexKey = hasComplexKey;

        OpenEntryCommand = new RelayCommand(() => openRequested(this), () => CanDrillIn);
        InspectKeyCommand = new RelayCommand(() => _inspectKeyRequested?.Invoke(this), () => CanInspectKey);
        InspectValueSourceCommand = new RelayCommand(() => _inspectValueSourceRequested?.Invoke(this), () => CanInspectValueSource);
        TogglePinCommand = new RelayCommand(() => togglePinRequested(this));
        ClearValueCommand = new RelayCommand(ClearValue, () => CanClearValue);
        DetachBindingCommand = new RelayCommand(() => DetachBinding(keepCurrentValue: true), () => CanDetachBinding);
        UpdateBindingTargetCommand = new RelayCommand(UpdateBindingTarget, () => CanUpdateBindingTarget);
        UpdateBindingSourceCommand = new RelayCommand(UpdateBindingSource, () => CanUpdateBindingSource);
        RevertSessionChangeCommand = new RelayCommand(RevertSessionChange, () => CanRevertSessionChange);
        CopyNameCommand = new RelayCommand(() => copyTextRequested?.Invoke(Name));
        CopyValueCommand = new RelayCommand(() => copyTextRequested?.Invoke(SummaryText));
        CopyPathCommand = new RelayCommand(() => copyTextRequested?.Invoke(GetCanonicalPath()));
        CopyExpressionCommand = new RelayCommand(() => copyTextRequested?.Invoke(ExpressionCopyText), () => HasExpressionText);
        RemoveItemCommand = new RelayCommand(() => _removeRequested?.Invoke(this), () => CanRemove);
        MoveUpCommand = new RelayCommand(() => _moveRequested?.Invoke(this, -1), () => CanMoveUp);
        MoveDownCommand = new RelayCommand(() => _moveRequested?.Invoke(this, 1), () => CanMoveDown);

        RefreshValue();
        SyncSessionModifiedState();
    }

    public object Owner => _owner;

    public PropertyEntryKey Key { get; }

    public PropertyEntryKind Kind { get; }

    public string Name { get; }

    public string GroupName { get; }

    public Type DeclaredType { get; }

    public Type RuntimeType => _value?.GetType() ?? DeclaredType;

    public Type EffectiveValueType => Nullable.GetUnderlyingType(RuntimeType) ?? RuntimeType;

    public AvaloniaProperty? AvaloniaProperty { get; }

    public PropertyInfo? PropertyInfo { get; }

    public FieldInfo? FieldInfo { get; }

    public int? CollectionIndex { get; set; }

    public object? DictionaryKey { get; }

    public object? CollectionKey { get; }

    public bool ShowKeyColumn { get; }

    public bool IsMonospaceKey { get; }

    public bool HasComplexKey { get; }

    public bool CanInspectKey => _inspectKeyRequested is not null && HasComplexKey && DictionaryKey is not null;

    public bool IsReadOnly { get; }

    public bool IsNonPublic { get; }

    public bool IsAttached { get; }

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
            OpenEntryCommand.RaiseCanExecuteChanged();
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
                ClearValueCommand.RaiseCanExecuteChanged();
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
        _inspectValueSourceRequested is not null &&
        AvaloniaProperty is not null &&
        _owner is AvaloniaObject;

    public bool CanDetachBinding =>
        _owner is AvaloniaObject &&
        AvaloniaProperty is not null &&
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
                RevertSessionChangeCommand.RaiseCanExecuteChanged();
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

    public bool CanRemove => _removeRequested is not null;

    public bool CanMoveUp
    {
        get => _canMoveUp && !_isReorderBlockedByView && _moveRequested is not null && !IsReadOnly;
        set
        {
            if (SetProperty(ref _canMoveUp, value))
            {
                MoveUpCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool CanMoveDown
    {
        get => _canMoveDown && !_isReorderBlockedByView && _moveRequested is not null && !IsReadOnly;
        set
        {
            if (SetProperty(ref _canMoveDown, value))
            {
                MoveDownCommand.RaiseCanExecuteChanged();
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
                MoveUpCommand.RaiseCanExecuteChanged();
                MoveDownCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string MoveUpToolTip => _isReorderBlockedByView ? "Clear sort or filter to reorder" : "Move up";

    public string MoveDownToolTip => _isReorderBlockedByView ? "Clear sort or filter to reorder" : "Move down";

    public string DragHandleToolTip => _isReorderBlockedByView ? "Clear sort or filter to reorder" : "Drag to reorder";

    public bool IsReorderable => _moveRequested is not null && !IsReadOnly;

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
                return _staticInterfaceName ?? string.Empty;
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

    public RelayCommand OpenEntryCommand { get; }

    public RelayCommand InspectKeyCommand { get; }

    public RelayCommand InspectValueSourceCommand { get; }

    public ICommand TogglePinCommand { get; }

    public RelayCommand ClearValueCommand { get; }

    public RelayCommand DetachBindingCommand { get; }

    public RelayCommand UpdateBindingTargetCommand { get; }

    public RelayCommand UpdateBindingSourceCommand { get; }

    public RelayCommand RevertSessionChangeCommand { get; }

    public ICommand CopyNameCommand { get; }

    public ICommand CopyValueCommand { get; }

    public ICommand CopyPathCommand { get; }

    public RelayCommand CopyExpressionCommand { get; }

    public RelayCommand RemoveItemCommand { get; }

    public RelayCommand MoveUpCommand { get; }

    public RelayCommand MoveDownCommand { get; }

    public string GetCanonicalPath()
    {
        return _pathBuilder(this);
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
            else if (_hasSnapshotValue)
            {
                nextValue = _snapshotValue;
            }
            else if (Kind == PropertyEntryKind.CollectionItem && _collectionAdapter is { } colAdapter)
            {
                var lookupKey = CollectionKey is int[] coords ? coords : (object?)CollectionIndex ?? CollectionKey;
                if (lookupKey is not null && colAdapter.TryGetValue(lookupKey, out var itemValue))
                {
                    nextValue = itemValue;
                }
            }
            else if (Kind == PropertyEntryKind.DictionaryEntry && DictionaryKey is { } dictKey && _collectionAdapter is { } dictAdapter)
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
                     _collectionAdapter is { } colAdapter)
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
                     _collectionAdapter is { } dictAdapter)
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
            _onValueSourceMutated?.Invoke();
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
            _onValueSourceMutated?.Invoke();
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
        _mutationRecorder.RecordMutation(
            new PropertyMutationRecord(
                _owner,
                GetCanonicalPath(),
                Name,
                avaloniaProperty,
                oldValue,
                _value,
                DateTimeOffset.Now,
                RootTarget: _rootTarget,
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
                ResourceOwnerLabel: _resourceOwnerLabel,
                ResourceThemeVariant: _resourceThemeVariant));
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

                _onValueSourceMutated?.Invoke();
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
                _onValueSourceMutated?.Invoke();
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
        ClearValueCommand.RaiseCanExecuteChanged();
        InspectValueSourceCommand.RaiseCanExecuteChanged();
        CopyExpressionCommand.RaiseCanExecuteChanged();
        UpdateBindingTargetCommand.RaiseCanExecuteChanged();
        UpdateBindingSourceCommand.RaiseCanExecuteChanged();
        DetachBindingCommand.RaiseCanExecuteChanged();
    }

    public void RevertSessionChange()
    {
        if (_mutationRecorder.RevertProperty(_owner, AvaloniaProperty, Kind, Name))
        {
            ErrorMessage = null;
            RefreshValue();
            _onValueSourceMutated?.Invoke();
        }

        SyncSessionModifiedState();
    }

    internal void SyncSessionModifiedState()
    {
        IsSessionModified = _mutationRecorder.IsModified(_owner, AvaloniaProperty, Kind, Name);
        CanRevertSessionChange = _mutationRecorder.CanRevertProperty(_owner, AvaloniaProperty, Kind, Name);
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
