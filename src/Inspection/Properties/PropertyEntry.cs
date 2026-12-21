using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Windows.Input;
using Avalonia.Media;
using OpenDevTools.Avalonia.Common;
using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Inspection.Properties.Collections;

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
    private readonly ICollectionAdapter? _collectionAdapter;
    private readonly string? _staticInterfaceName;
    private readonly bool _hasSnapshotValue;
    private readonly object? _snapshotValue;

    private object? _value;
    private BindingPriority? _priority;
    private string _diagnosticText = string.Empty;
    private bool _isPinned;
    private bool _isFirstInGroup;
    private bool _showGroupHeader;
    private string _groupHeaderText = string.Empty;
    private bool _isActiveDrillIn;
    private bool _isSessionModified;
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
        Action<PropertyEntry>? inspectKeyRequested = null)
    {
        _owner = owner;
        _rootTarget = rootTarget ?? owner;
        _pathBuilder = pathBuilder;
        _mutationRecorder = mutationRecorder;
        _removeRequested = removeRequested;
        _moveRequested = moveRequested;
        _inspectKeyRequested = inspectKeyRequested;
        _collectionAdapter = collectionAdapter;
        _staticInterfaceName = staticInterfaceName;
        _hasSnapshotValue = hasSnapshotValue;
        _snapshotValue = snapshotValue;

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
        TogglePinCommand = new RelayCommand(() => togglePinRequested(this));
        ClearValueCommand = new RelayCommand(ClearValue, () => CanClearValue);
        RevertSessionChangeCommand = new RelayCommand(RevertSessionChange, () => IsSessionModified);
        CopyNameCommand = new RelayCommand(() => copyTextRequested?.Invoke(Name));
        CopyValueCommand = new RelayCommand(() => copyTextRequested?.Invoke(SummaryText));
        CopyPathCommand = new RelayCommand(() => copyTextRequested?.Invoke(GetCanonicalPath()));
        RemoveItemCommand = new RelayCommand(() => _removeRequested?.Invoke(this), () => CanRemove);
        MoveUpCommand = new RelayCommand(() => _moveRequested?.Invoke(this, -1), () => CanMoveUp);
        MoveDownCommand = new RelayCommand(() => _moveRequested?.Invoke(this, 1), () => CanMoveDown);

        RefreshValue();
        SyncSessionModifiedState();
    }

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
                RaisePropertyChanged(nameof(HasPriorityBadge));
                RaisePropertyChanged(nameof(PriorityBadgeBrushKey));
                RaisePropertyChanged(nameof(IsLocalValue));
                RaisePropertyChanged(nameof(CanClearValue));
                ClearValueCommand.RaiseCanExecuteChanged();
            }
        }
    }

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

    public bool HasPriorityBadge => !string.IsNullOrEmpty(PriorityText) && _priority != BindingPriority.Unset;

    public string PriorityBadgeBrushKey => _priority switch
    {
        BindingPriority.LocalValue => "DevPriorityLocalBrush",
        BindingPriority.Style or BindingPriority.StyleTrigger or BindingPriority.Template => "DevPriorityStyleBrush",
        BindingPriority.Animation => "DevWarnBrush",
        _ => "DevMutedTextBrush",
    };

    public string DiagnosticText
    {
        get => _diagnosticText;
        private set => SetProperty(ref _diagnosticText, value);
    }

    public bool IsUnset => AvaloniaProperty is { IsDirect: false } && _priority == BindingPriority.Unset;

    public bool IsLocalValue => _priority == BindingPriority.LocalValue;

    public bool IsSessionModified
    {
        get => _isSessionModified;
        private set
        {
            if (SetProperty(ref _isSessionModified, value))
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
        _priority is not null and not BindingPriority.Unset;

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

    public ISolidColorBrush? ColorPreviewBrush => _value switch
    {
        Color color => new SolidColorBrush(color),
        ISolidColorBrush solid => new SolidColorBrush(solid.Color, solid.Opacity),
        _ => null,
    };

    public bool HasColorPreview => _value is Color or ISolidColorBrush;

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

    public string SearchText => $"{Name} {TypeName} {SummaryText} {GroupName}";

    public RelayCommand OpenEntryCommand { get; }

    public RelayCommand InspectKeyCommand { get; }

    public ICommand TogglePinCommand { get; }

    public RelayCommand ClearValueCommand { get; }

    public RelayCommand RevertSessionChangeCommand { get; }

    public ICommand CopyNameCommand { get; }

    public ICommand CopyValueCommand { get; }

    public ICommand CopyPathCommand { get; }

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
            var nextDiagnostic = string.Empty;

            if (AvaloniaProperty is { } ap && _owner is AvaloniaObject ao)
            {
                var diagnostic = ao.GetDiagnostic(ap);
                nextValue = diagnostic.Value;
                nextPriority = diagnostic.Priority;
                nextDiagnostic = diagnostic.Diagnostic ?? string.Empty;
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

            _mutationRecorder.RecordMutation(
                new PropertyMutationRecord(
                    _owner,
                    GetCanonicalPath(),
                    Name,
                    AvaloniaProperty,
                    oldValue,
                    _value,
                    DateTimeOffset.Now,
                    RootTarget: _rootTarget,
                    EntryKind: Kind,
                    MutationKind: PropertyMutationKind.SetValue,
                    OldPriority: oldPriority,
                    HadLocalValue: hadLocalValue,
                    ClrProperty: PropertyInfo,
                    ClrField: FieldInfo,
                    IsAttached: IsAttached));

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
        try
        {
            ao.ClearValue(ap);
            ErrorMessage = null;
            RefreshValue();

            _mutationRecorder.RecordMutation(
                new PropertyMutationRecord(
                    _owner,
                    GetCanonicalPath(),
                    Name,
                    ap,
                    oldValue,
                    _value,
                    DateTimeOffset.Now,
                    RootTarget: _rootTarget,
                    EntryKind: Kind,
                    MutationKind: PropertyMutationKind.ClearValue,
                    OldPriority: oldPriority,
                    HadLocalValue: hadLocalValue,
                    IsAttached: IsAttached));

            SyncSessionModifiedState();
        }
        catch (Exception ex)
        {
            ErrorMessage = (ex.InnerException ?? ex).Message;
        }
    }

    public void RevertSessionChange()
    {
        if (_mutationRecorder.RevertProperty(_owner, AvaloniaProperty, Kind, Name))
        {
            ErrorMessage = null;
            RefreshValue();
        }

        SyncSessionModifiedState();
    }

    internal void SyncSessionModifiedState()
    {
        IsSessionModified = _mutationRecorder.IsModified(_owner, AvaloniaProperty, Kind, Name);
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
