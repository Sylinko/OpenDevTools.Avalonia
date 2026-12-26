using System.Collections.Specialized;
using System.Reflection;
using Avalonia.Input.Platform;
using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Inspection.Properties.Collections;
using OpenDevTools.Avalonia.Services;

namespace OpenDevTools.Avalonia.Inspection.Properties;

internal enum PropertyPaneKind
{
    Object,
    Collection,
    Dictionary,
}

internal sealed record PropertyPaneFilterState(
    FilterMatcherState Filter,
    bool ShowUnsetProperties = true,
    bool ShowReadOnlyProperties = true,
    bool ShowAttachedProperties = true,
    bool ShowClrMembers = true,
    bool ShowNonPublicMembers = false,
    bool ShowOnlyModified = false,
    bool ShowOnlyExpressions = false,
    bool ShowOnlyBindingErrors = false)
{
    public static PropertyPaneFilterState Default { get; } = new(FilterMatcherState.Default);

    public PropertyPaneFilterState ForChildPane() => this with { Filter = Filter.WithoutText() };
}

internal sealed class ValueSourceInspectRequestEventArgs(PropertyEntry entry, Control? anchor = null) : EventArgs
{
    public PropertyEntry Entry { get; } = entry;

    public Control? Anchor { get; } = anchor;
}

internal sealed class PropertyPaneViewModel : ObservableObject, IDisposable
{
    private const BindingFlags MemberFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const int DefaultPageSize = 200;
    private const int DeferredPageSize = 100;
    private const int MaxLoadAllCount = 2_000;

    private readonly PropertiesExplorerViewModel _explorer;
    private readonly CompositeDisposable _subscriptions = new();
    private readonly List<PropertyEntry> _allEntries = [];
    private readonly Dictionary<AvaloniaProperty, List<PropertyEntry>> _avaloniaEntryMap = [];
    private readonly Dictionary<string, List<PropertyEntry>> _nameEntryMap = new(StringComparer.Ordinal);
    private readonly HashSet<string> _dirtyNames = new(StringComparer.Ordinal);
    private readonly HashSet<AvaloniaProperty> _dirtyAvaloniaProperties = [];
    private readonly HashSet<PropertyEntry> _editingEntries = [];
    private readonly HashSet<PropertyEntry> _deferredDirtyEntries = [];
    private readonly LiveRefreshScheduler _refreshScheduler;

    private bool _hasPendingCollectionRebuild;
    private bool _hasDeferredStructuralRebuild;
    private bool _isApplyingContainerMutation;
    private bool _isDisposed;
    private PropertyEntry? _selectedEntry;
    private bool _showUnsetProperties = true;
    private bool _showReadOnlyProperties = true;
    private bool _showNonPublicMembers;
    private bool _showAttachedProperties = true;
    private bool _showClrMembers = true;
    private bool _showOnlyModified;
    private bool _showOnlyExpressions;
    private bool _showOnlyBindingErrors;
    private string _newItemText = string.Empty;
    private string _newDictionaryKeyText = string.Empty;
    private InstantiableTypeOption? _selectedAddType;
    private string? _mutationError;
    private bool _isCloseable;
    private ContainerViewSection _activeContainerSection = ContainerViewSection.Elements;
    private ContainerSortColumn _sortColumn = ContainerSortColumn.None;
    private ContainerSortDirection _sortDirection = ContainerSortDirection.None;
    private int _itemLoadLimit = DefaultPageSize;
    private int _loadedElementCount;
    private int? _totalCollectionCount;
    private int _propertyCount;
    private PropertyEntry? _draftValueEntry;
    private DraftValueBox? _draftValueBox;
    private bool _isDraftValueDirty;

    public PropertyPaneViewModel(
        PropertiesExplorerViewModel explorer,
        object target,
        PropertyPathSegment segment,
        IReadOnlyList<PropertyPathSegment> pathFromRoot,
        bool isCloseable,
        PropertyPaneFilterState? initialFilterState = null)
    {
        _explorer = explorer ?? throw new ArgumentNullException(nameof(explorer));
        Target = target ?? throw new ArgumentNullException(nameof(target));
        Segment = segment ?? throw new ArgumentNullException(nameof(segment));
        PathFromRoot = pathFromRoot;
        _isCloseable = isCloseable;

        Filter = new FilterMatcher();
        if (initialFilterState is not null)
        {
            _showUnsetProperties = initialFilterState.ShowUnsetProperties;
            _showReadOnlyProperties = initialFilterState.ShowReadOnlyProperties;
            _showAttachedProperties = initialFilterState.ShowAttachedProperties;
            _showClrMembers = initialFilterState.ShowClrMembers;
            _showNonPublicMembers = initialFilterState.ShowNonPublicMembers;
            _showOnlyModified = initialFilterState.ShowOnlyModified;
            _showOnlyExpressions = initialFilterState.ShowOnlyExpressions;
            _showOnlyBindingErrors = initialFilterState.ShowOnlyBindingErrors;
            Filter.ApplyState(initialFilterState.Filter, notify: false);
        }

        Filter.FilterChanged += OnFilterChanged;
        _subscriptions.Add(Disposable.Create(() => Filter.FilterChanged -= OnFilterChanged));

        CollectionAdapter = CollectionAdapterRegistry.TryCreate(target);
        if (CollectionAdapter is not null)
        {
            _subscriptions.Add(CollectionAdapter);
            PaneKind = CollectionAdapter.Kind == CollectionKind.Map
                ? PropertyPaneKind.Dictionary
                : PropertyPaneKind.Collection;
            ElementType = CollectionAdapter.ValueType;
            KeyType = CollectionAdapter.KeyType;
            CollectionCapabilities caps;
            try
            {
                caps = CollectionAdapter.Capabilities;
            }
            catch (Exception ex)
            {
                caps = CollectionCapabilities.None;
                _mutationError = (ex.InnerException ?? ex).Message;
            }

            IsReadOnlyCollection = !caps.HasFlag(CollectionCapabilities.CanAdd) &&
                !caps.HasFlag(CollectionCapabilities.CanReplace) &&
                !caps.HasFlag(CollectionCapabilities.CanRemove);
            _itemLoadLimit = CollectionAdapter.Kind == CollectionKind.Deferred ? DeferredPageSize : DefaultPageSize;
        }
        else
        {
            PaneKind = PropertyPaneKind.Object;
            ElementType = typeof(object);
            IsReadOnlyCollection = true;
        }

        AddableTypes = CollectionAdapter is not null && !IsReadOnlyCollection && SafeHasCapability(CollectionAdapter, CollectionCapabilities.CanAdd)
            ? TypeInstantiationCatalog.GetOptionsFor(ElementType)
            : [];
        _selectedAddType = AddableTypes.Count > 0 ? AddableTypes[0] : null;

        CloseCommand = new RelayCommand(() => _explorer.CloseFrame(this), () => IsCloseable);
        ForceRefreshCommand = new RelayCommand(ForceRefresh);
        AddCollectionItemCommand = new RelayCommand(() => TryAddItem(), () => CanAddItem);
        AddDictionaryEntryCommand = new RelayCommand(() => TryAddItem(), () => CanAddDictionaryEntry);
        SwitchToElementsCommand = new RelayCommand(() => ActiveContainerSection = ContainerViewSection.Elements);
        SwitchToPropertiesCommand = new RelayCommand(() => ActiveContainerSection = ContainerViewSection.Properties);
        SortByKeyCommand = new RelayCommand(() => ToggleSort(ContainerSortColumn.Key));
        SortByValueCommand = new RelayCommand(() => ToggleSort(ContainerSortColumn.Value));
        EvaluateDeferredCommand = new RelayCommand(EvaluateDeferred, () => ShowDeferredEvaluatePrompt);
        LoadMoreItemsCommand = new RelayCommand(LoadMoreItems, () => HasMoreItems);
        LoadAllItemsCommand = new RelayCommand(LoadAllItems, () => CanLoadAllItems);
        ReEvaluateDeferredCommand = new RelayCommand(ReEvaluateDeferred, () => ShowReEvaluateButton);
        ToggleUnsetCommand = new RelayCommand(() => ShowUnsetProperties = !ShowUnsetProperties);
        ToggleNonPublicCommand = new RelayCommand(() => ShowNonPublicMembers = !ShowNonPublicMembers);
        ToggleAttachedCommand = new RelayCommand(() => ShowAttachedProperties = !ShowAttachedProperties);
        ResetFilterOptionsCommand = new RelayCommand(ResetFilterOptions, () => HasCustomFilterOptions);

        _refreshScheduler = new LiveRefreshScheduler(
            ProcessPendingRefreshes,
            _explorer.RefreshHold,
            TimeSpan.FromMilliseconds(80),
            priority: DispatcherPriority.Background,
            canRefresh: () => !_isDisposed);
        _subscriptions.Add(_refreshScheduler);

        SubscribeToTarget(target);
        _explorer.MutationRecorder.EntriesChanged += OnMutationEntriesChanged;
        _subscriptions.Add(Disposable.Create(() => _explorer.MutationRecorder.EntriesChanged -= OnMutationEntriesChanged));
        RebuildAllEntries();
    }

    public PropertiesExplorerViewModel Explorer => _explorer;

    internal bool IsDisposed => _isDisposed;

    public object Target { get; }

    public PropertyPathSegment Segment { get; }

    public IReadOnlyList<PropertyPathSegment> PathFromRoot { get; }

    public ICollectionAdapter? CollectionAdapter { get; }

    public PropertyPaneKind PaneKind { get; }

    public Type? KeyType { get; }

    public Type ElementType { get; }

    public bool IsReadOnlyCollection { get; }

    public bool IsContainerPane => CollectionAdapter is not null;

    public bool IsDictionaryPane => PaneKind == PropertyPaneKind.Dictionary;

    public bool IsShowingContainerElements => IsContainerPane && _activeContainerSection == ContainerViewSection.Elements;

    public bool IsShowingObjectProperties => !IsContainerPane || _activeContainerSection == ContainerViewSection.Properties;

    public bool IsSingleColumnElements => IsShowingContainerElements && CollectionAdapter?.Kind == CollectionKind.Set;

    public bool CanAddItem => SafeHasCapability(CollectionAdapter, CollectionCapabilities.CanAdd);

    public bool ShowAddItemButton => IsShowingContainerElements && CanAddItem;

    public bool CanReorderCollection => IsShowingContainerElements && SafeHasCapability(CollectionAdapter, CollectionCapabilities.CanReorder);

    public bool CanAddCollectionItem => PaneKind == PropertyPaneKind.Collection && CanAddItem;

    public bool CanAddDictionaryEntry => PaneKind == PropertyPaneKind.Dictionary && CanAddItem;

    public bool ShowAddTypeSelector => AddableTypes.Count > 1;

    public bool ShowUnorderedBadge => IsContainerPane && CollectionAdapter?.Kind == CollectionKind.Set;

    public bool ShowFixedSizeBadge =>
        CollectionAdapter is { Kind: CollectionKind.Indexed } adapter &&
        SafeHasCapability(adapter, CollectionCapabilities.CanReplace) &&
        !SafeHasCapability(adapter, CollectionCapabilities.CanAdd);

    public bool ShowDeferredBadge => CollectionAdapter?.Kind == CollectionKind.Deferred;

    public bool ShowReadOnlyBadge =>
        IsContainerPane &&
        IsReadOnlyCollection &&
        CollectionAdapter?.Kind != CollectionKind.Deferred;

    public ContainerViewSection ActiveContainerSection
    {
        get => _activeContainerSection;
        set
        {
            if (!SetProperty(ref _activeContainerSection, value))
            {
                return;
            }

            RebuildVisibleEntries();
        }
    }

    public object? SelectedContainerSectionOption
    {
        get => _activeContainerSection;
        set
        {
            if (value is ContainerViewSection section)
            {
                ActiveContainerSection = section;
            }
        }
    }

    public string ElementsTabLabel => CollectionAdapter?.Kind == CollectionKind.Map ? "Entries" : "Items";

    public string ElementsTabCountText
    {
        get
        {
            if (CollectionAdapter is null)
            {
                return string.Empty;
            }

            if (CollectionAdapter.Kind == CollectionKind.Deferred && !CollectionAdapter.IsEvaluated)
            {
                return "?";
            }

            if (_totalCollectionCount is { } total)
            {
                return total.ToString("N0", CultureInfo.InvariantCulture);
            }

            return $"{_loadedElementCount.ToString("N0", CultureInfo.InvariantCulture)}+";
        }
    }

    public string PropertiesTabCountText => _propertyCount.ToString("N0", CultureInfo.InvariantCulture);

    public string FilterPlaceholderText => IsShowingContainerElements
        ? CollectionAdapter?.Kind == CollectionKind.Map ? "Filter entries..." : "Filter items..."
        : "Filter properties...";

    public ContainerSortColumn SortColumn => _sortColumn;

    public ContainerSortDirection SortDirection => _sortDirection;

    public string PrimaryColumnHeaderText => CollectionAdapter?.Kind switch
    {
        CollectionKind.Map => "Key",
        CollectionKind.Set => "Member",
        _ => "Index",
    };

    public bool ShowSecondaryColumnHeader =>
        CollectionAdapter?.Kind is CollectionKind.Indexed or CollectionKind.Map or CollectionKind.Deferred;

    public bool ShowContainerColumnHeader =>
        IsShowingContainerElements && !ShowDeferredEvaluatePrompt;

    public bool IsKeySorted => _sortColumn == ContainerSortColumn.Key && _sortDirection != ContainerSortDirection.None;

    public bool IsValueSorted => _sortColumn == ContainerSortColumn.Value && _sortDirection != ContainerSortDirection.None;

    public DevIconKind KeySortIconKind => _sortColumn == ContainerSortColumn.Key && _sortDirection == ContainerSortDirection.Descending
        ? DevIconKind.ArrowDown
        : DevIconKind.ArrowUp;

    public DevIconKind ValueSortIconKind => _sortColumn == ContainerSortColumn.Value && _sortDirection == ContainerSortDirection.Descending
        ? DevIconKind.ArrowDown
        : DevIconKind.ArrowUp;

    public bool ShowDeferredEvaluatePrompt =>
        IsShowingContainerElements &&
        CollectionAdapter is { Kind: CollectionKind.Deferred, IsEvaluated: false };

    public string DeferredSequenceTitle
    {
        get
        {
            var type = Target.GetType();
            if (type.Name.StartsWith('<'))
            {
                return ElementType != typeof(object)
                    ? $"IEnumerable<{PropertyEntry.FormatTypeName(ElementType)}>"
                    : "IEnumerable";
            }

            return PropertyEntry.FormatTypeName(type);
        }
    }

    public bool ShowEmptyElementsState =>
        IsShowingContainerElements &&
        !ShowDeferredEvaluatePrompt &&
        VisibleEntries.Count == 0;

    public string EmptyElementsMessage
    {
        get
        {
            if (HasMutationError)
            {
                return $"Failed to enumerate items: {_mutationError}";
            }

            if (Filter.HasActiveFilter)
            {
                return "No matching items.";
            }

            return CollectionAdapter?.Kind switch
            {
                CollectionKind.Deferred => "Sequence yielded no items.",
                CollectionKind.Map => "No entries.",
                _ => "No items.",
            };
        }
    }

    public bool ShowJumpToPropertiesHint =>
        ShowEmptyElementsState &&
        !Filter.HasActiveFilter &&
        Target is IResourceDictionary rd &&
        (rd.MergedDictionaries.Count > 0 || rd.ThemeDictionaries.Count > 0);

    public bool ShowPaginationBar =>
        IsShowingContainerElements &&
        !ShowDeferredEvaluatePrompt &&
        (HasMoreItems || (CollectionAdapter is { Kind: CollectionKind.Deferred, IsEvaluated: true }));

    public string PaginationStatusText
    {
        get
        {
            if (_totalCollectionCount is { } total)
            {
                return $"Showing {_loadedElementCount.ToString("N0", CultureInfo.InvariantCulture)} of {total.ToString("N0", CultureInfo.InvariantCulture)}";
            }

            return HasMoreItems
                ? $"Loaded {_loadedElementCount.ToString("N0", CultureInfo.InvariantCulture)} items"
                : $"Evaluated {_loadedElementCount.ToString("N0", CultureInfo.InvariantCulture)} items";
        }
    }

    public string LoadMoreText => CollectionAdapter?.Kind == CollectionKind.Deferred
        ? $"Load +{DeferredPageSize}"
        : $"Load +{DefaultPageSize}";

    public bool HasMoreItems { get; private set; }

    public bool CanLoadAllItems => HasMoreItems && _totalCollectionCount is <= MaxLoadAllCount;

    public bool ShowReEvaluateButton => CollectionAdapter is { Kind: CollectionKind.Deferred, IsEvaluated: true };

    public string KeyTypeDisplayName => KeyType is null ? "string" : PropertyEntry.FormatTypeName(KeyType);

    public string AddKeyPlaceholderText => KeyType is null
        ? "Key"
        : $"Key ({PropertyEntry.FormatTypeName(KeyType)})";

    public string AddValuePlaceholderText => $"Value ({PropertyEntry.FormatTypeName(_selectedAddType?.Type ?? ElementType)})";

    public string AddDialogTitle => CollectionAdapter?.Kind == CollectionKind.Map ? "Add entry" : "Add item";

    public PropertyEntry? DraftValueEntry
    {
        get => _draftValueEntry;
        private set => SetProperty(ref _draftValueEntry, value);
    }

    public bool ShowDraftValueEditor => _draftValueEntry is not null && !IsLeafFallbackOnly(_draftValueEntry.DeclaredType);

    public bool ShowAddTextFallback => _draftValueEntry is null || IsLeafFallbackOnly(_draftValueEntry.DeclaredType);

    public bool ShowPaneHeader => _explorer.IsColumnsMode;

    public bool ShowFilterBarCount => !ShowPaneHeader && (!IsContainerPane || Filter.HasActiveFilter);

    public bool HasCustomFilterOptions =>
        !ShowUnsetProperties ||
        !ShowReadOnlyProperties ||
        !ShowAttachedProperties ||
        !ShowClrMembers ||
        ShowNonPublicMembers ||
        ShowOnlyModified ||
        ShowOnlyExpressions ||
        ShowOnlyBindingErrors;

    public string Title => Segment.DisplayLabel;

    public string TypeSubtitle => PropertyEntry.FormatTypeName(Target.GetType());

    public bool IsCloseable
    {
        get => _isCloseable;
        set
        {
            if (SetProperty(ref _isCloseable, value))
            {
                CloseCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public FilterMatcher Filter { get; }

    public PropertyPaneFilterState CaptureFilterState()
    {
        return new PropertyPaneFilterState(
            Filter.CaptureState(),
            _showUnsetProperties,
            _showReadOnlyProperties,
            _showAttachedProperties,
            _showClrMembers,
            _showNonPublicMembers,
            _showOnlyModified,
            _showOnlyExpressions,
            _showOnlyBindingErrors);
    }

    public BulkObservableCollection<PropertyEntry> VisibleEntries { get; } = [];

    public IReadOnlyList<InstantiableTypeOption> AddableTypes { get; }

    public InstantiableTypeOption? SelectedAddType
    {
        get => _selectedAddType;
        set
        {
            if (SetProperty(ref _selectedAddType, value))
            {
                MutationError = null;
                RaisePropertyChanged(nameof(AddValuePlaceholderText));
                if (_draftValueBox is not null)
                {
                    PrepareAddDraft();
                }
            }
        }
    }

    public string NewItemText
    {
        get => _newItemText;
        set => SetProperty(ref _newItemText, value);
    }

    public string NewDictionaryKeyText
    {
        get => _newDictionaryKeyText;
        set => SetProperty(ref _newDictionaryKeyText, value);
    }

    public string? MutationError
    {
        get => _mutationError;
        private set
        {
            if (SetProperty(ref _mutationError, value))
            {
                RaisePropertyChanged(nameof(HasMutationError));
            }
        }
    }

    public bool HasMutationError => !string.IsNullOrEmpty(_mutationError);

    public bool ShowUnsetProperties
    {
        get => _showUnsetProperties;
        set
        {
            if (SetProperty(ref _showUnsetProperties, value))
            {
                RaisePropertyChanged(nameof(HasCustomFilterOptions));
                RaisePropertyChanged(nameof(UnsetIconKind));
                ResetFilterOptionsCommand.RaiseCanExecuteChanged();
                RebuildVisibleEntries();
            }
        }
    }

    public bool ShowReadOnlyProperties
    {
        get => _showReadOnlyProperties;
        set
        {
            if (SetProperty(ref _showReadOnlyProperties, value))
            {
                RaisePropertyChanged(nameof(HasCustomFilterOptions));
                ResetFilterOptionsCommand.RaiseCanExecuteChanged();
                RebuildVisibleEntries();
            }
        }
    }

    public bool ShowNonPublicMembers
    {
        get => _showNonPublicMembers;
        set
        {
            if (SetProperty(ref _showNonPublicMembers, value))
            {
                RaisePropertyChanged(nameof(HasCustomFilterOptions));
                ResetFilterOptionsCommand.RaiseCanExecuteChanged();
                RebuildVisibleEntries();
            }
        }
    }

    public bool ShowAttachedProperties
    {
        get => _showAttachedProperties;
        set
        {
            if (SetProperty(ref _showAttachedProperties, value))
            {
                RaisePropertyChanged(nameof(HasCustomFilterOptions));
                ResetFilterOptionsCommand.RaiseCanExecuteChanged();
                RebuildVisibleEntries();
            }
        }
    }

    public bool ShowClrMembers
    {
        get => _showClrMembers;
        set
        {
            if (SetProperty(ref _showClrMembers, value))
            {
                RaisePropertyChanged(nameof(HasCustomFilterOptions));
                ResetFilterOptionsCommand.RaiseCanExecuteChanged();
                RebuildVisibleEntries();
            }
        }
    }

    public bool ShowOnlyModified
    {
        get => _showOnlyModified;
        set
        {
            if (SetProperty(ref _showOnlyModified, value))
            {
                RaisePropertyChanged(nameof(HasCustomFilterOptions));
                ResetFilterOptionsCommand.RaiseCanExecuteChanged();
                RebuildVisibleEntries();
            }
        }
    }

    public bool ShowOnlyExpressions
    {
        get => _showOnlyExpressions;
        set
        {
            if (SetProperty(ref _showOnlyExpressions, value))
            {
                RaisePropertyChanged(nameof(HasCustomFilterOptions));
                ResetFilterOptionsCommand.RaiseCanExecuteChanged();
                RebuildVisibleEntries();
            }
        }
    }

    public bool ShowOnlyBindingErrors
    {
        get => _showOnlyBindingErrors;
        set
        {
            if (SetProperty(ref _showOnlyBindingErrors, value))
            {
                RaisePropertyChanged(nameof(HasCustomFilterOptions));
                ResetFilterOptionsCommand.RaiseCanExecuteChanged();
                RebuildVisibleEntries();
            }
        }
    }

    /// <summary>
    /// Pure visual selection highlight. Setting this property intentionally has ZERO navigation side effects.
    /// Explicit user navigation must go through <see cref="RequestOpenEntry"/>.
    /// </summary>
    public PropertyEntry? SelectedEntry
    {
        get => _selectedEntry;
        set => SetProperty(ref _selectedEntry, value);
    }

    public int VisibleCount => VisibleEntries.Count;

    public int TotalCount => _allEntries.Count;

    public string CountText
    {
        get
        {
            if (IsShowingContainerElements)
            {
                if (CollectionAdapter is { Kind: CollectionKind.Deferred, IsEvaluated: false })
                {
                    return "?";
                }

                return Filter.HasActiveFilter
                    ? $"{VisibleCount}/{_loadedElementCount}"
                    : ElementsTabCountText;
            }

            if (IsContainerPane)
            {
                return VisibleCount == _propertyCount ? $"{_propertyCount}" : $"{VisibleCount}/{_propertyCount}";
            }

            return VisibleCount == TotalCount ? $"{TotalCount}" : $"{VisibleCount}/{TotalCount}";
        }
    }

    public DevIconKind UnsetIconKind => _showUnsetProperties ? DevIconKind.Eye : DevIconKind.EyeOff;

    public RelayCommand CloseCommand { get; }

    public ICommand ForceRefreshCommand { get; }

    public RelayCommand ResetFilterOptionsCommand { get; }

    public RelayCommand AddCollectionItemCommand { get; }

    public RelayCommand AddDictionaryEntryCommand { get; }

    public RelayCommand SwitchToElementsCommand { get; }

    public RelayCommand SwitchToPropertiesCommand { get; }

    public RelayCommand SortByKeyCommand { get; }

    public RelayCommand SortByValueCommand { get; }

    public RelayCommand EvaluateDeferredCommand { get; }

    public RelayCommand LoadMoreItemsCommand { get; }

    public RelayCommand LoadAllItemsCommand { get; }

    public RelayCommand ReEvaluateDeferredCommand { get; }

    public ICommand ToggleUnsetCommand { get; }

    public ICommand ToggleNonPublicCommand { get; }

    public ICommand ToggleAttachedCommand { get; }

    public event EventHandler<PropertyEntry>? ScrollToEntryRequested;

    public event EventHandler<ValueSourceInspectRequestEventArgs>? ValueSourceInspectRequested;

    public event EventHandler? ItemAdded;

    public void PrepareAddDraft()
    {
        ClearAddDraft();
        var targetType = _selectedAddType?.Type ?? ElementType;
        var initialValue = CreateDefaultDraftValue(targetType);
        _draftValueBox = new DraftValueBox { Value = initialValue };

        var valueProp = typeof(DraftValueBox).GetProperty(nameof(DraftValueBox.Value));
        DraftValueEntry = new PropertyEntry(
            _draftValueBox,
            new PropertyEntryDescriptor(
                new PropertyEntryKey(PropertyEntryKind.ClrProperty, "__draft__"),
                PropertyEntryKind.ClrProperty,
                "Value",
                "Draft",
                targetType,
                IsReadOnly: false,
                IsNonPublic: false,
                IsAttached: false,
                PropertyInfo: valueProp),
            new PropertyEntryCallbacks(
                static _ => string.Empty,
                NullPropertyMutationRecorder.Instance,
                static _ => { },
                static _ => { }));
        DraftValueEntry.PropertyChanged += OnDraftEntryPropertyChanged;
        RaisePropertyChanged(nameof(ShowDraftValueEditor));
        RaisePropertyChanged(nameof(ShowAddTextFallback));
        RaisePropertyChanged(nameof(AddValuePlaceholderText));
    }

    public void ClearAddDraft()
    {
        if (DraftValueEntry is not null)
        {
            DraftValueEntry.PropertyChanged -= OnDraftEntryPropertyChanged;
        }

        DraftValueEntry = null;
        _draftValueBox = null;
        _isDraftValueDirty = false;
        NewItemText = string.Empty;
        MutationError = null;
        RaisePropertyChanged(nameof(ShowDraftValueEditor));
        RaisePropertyChanged(nameof(ShowAddTextFallback));
    }

    private void OnDraftEntryPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PropertyEntry.Value))
        {
            _isDraftValueDirty = true;
            MutationError = null;
        }
    }

    private object? CreateDefaultDraftValue(Type targetType)
    {
        if (_selectedAddType is { } option)
        {
            try
            {
                return option.Factory();
            }
            catch
            {
                return null;
            }
        }

        var underlying = Nullable.GetUnderlyingType(targetType) ?? targetType;
        if (underlying == typeof(string))
        {
            return string.Empty;
        }

        return underlying.IsValueType && Nullable.GetUnderlyingType(targetType) is null
            ? Activator.CreateInstance(underlying)
            : null;
    }

    private static bool IsLeafFallbackOnly(Type type)
    {
        var effective = Nullable.GetUnderlyingType(type) ?? type;
        return effective == typeof(object) || effective.IsInterface || effective.IsAbstract;
    }

    private void ToggleSort(ContainerSortColumn column)
    {
        if (_sortColumn != column)
        {
            _sortColumn = column;
            _sortDirection = ContainerSortDirection.Ascending;
        }
        else
        {
            _sortDirection = _sortDirection switch
            {
                ContainerSortDirection.None => ContainerSortDirection.Ascending,
                ContainerSortDirection.Ascending => ContainerSortDirection.Descending,
                _ => ContainerSortDirection.None,
            };

            if (_sortDirection == ContainerSortDirection.None)
            {
                _sortColumn = ContainerSortColumn.None;
            }
        }

        RaiseSortPropertiesChanged();
        RebuildVisibleEntries();
    }

    private void EvaluateDeferred()
    {
        if (CollectionAdapter is not { Kind: CollectionKind.Deferred } adapter)
        {
            return;
        }

        MutationError = null;
        try
        {
            adapter.Evaluate(_itemLoadLimit);
        }
        catch (Exception ex)
        {
            MutationError = (ex.InnerException ?? ex).Message;
        }

        RebuildAllEntries();
    }

    private void LoadMoreItems()
    {
        if (CollectionAdapter is null)
        {
            return;
        }

        var step = CollectionAdapter.Kind == CollectionKind.Deferred ? DeferredPageSize : DefaultPageSize;
        _itemLoadLimit += step;
        MutationError = null;
        if (CollectionAdapter.Kind == CollectionKind.Deferred && CollectionAdapter.IsEvaluated)
        {
            try
            {
                CollectionAdapter.Evaluate(_itemLoadLimit);
            }
            catch (Exception ex)
            {
                MutationError = (ex.InnerException ?? ex).Message;
            }
        }

        RebuildAllEntries();
    }

    private void LoadAllItems()
    {
        if (CollectionAdapter is null || _totalCollectionCount is not { } total || total > MaxLoadAllCount)
        {
            return;
        }

        _itemLoadLimit = total;
        RebuildAllEntries();
    }

    private void ReEvaluateDeferred()
    {
        if (CollectionAdapter is not { Kind: CollectionKind.Deferred } adapter)
        {
            return;
        }

        _itemLoadLimit = DeferredPageSize;
        MutationError = null;
        adapter.ResetEvaluation();
        try
        {
            adapter.Evaluate(_itemLoadLimit);
        }
        catch (Exception ex)
        {
            MutationError = (ex.InnerException ?? ex).Message;
        }

        RebuildAllEntries();
    }

    private void RaiseContainerViewStateChanged()
    {
        RaisePropertyChanged(nameof(SelectedContainerSectionOption));
        RaisePropertyChanged(nameof(IsShowingContainerElements));
        RaisePropertyChanged(nameof(IsShowingObjectProperties));
        RaisePropertyChanged(nameof(IsSingleColumnElements));
        RaisePropertyChanged(nameof(FilterPlaceholderText));
        RaisePropertyChanged(nameof(ShowContainerColumnHeader));
        RaisePropertyChanged(nameof(ShowDeferredEvaluatePrompt));
        RaisePropertyChanged(nameof(ShowEmptyElementsState));
        RaisePropertyChanged(nameof(EmptyElementsMessage));
        RaisePropertyChanged(nameof(ShowJumpToPropertiesHint));
        RaisePropertyChanged(nameof(ShowAddItemButton));
        RaisePropertyChanged(nameof(CanReorderCollection));
        RaisePropertyChanged(nameof(ShowPaginationBar));
        RaisePropertyChanged(nameof(PaginationStatusText));
        RaisePropertyChanged(nameof(HasMoreItems));
        RaisePropertyChanged(nameof(CanLoadAllItems));
        RaisePropertyChanged(nameof(ShowReEvaluateButton));
        RaisePropertyChanged(nameof(ElementsTabCountText));
        RaisePropertyChanged(nameof(PropertiesTabCountText));
        RaisePropertyChanged(nameof(CountText));
        RaisePropertyChanged(nameof(ShowFilterBarCount));
        EvaluateDeferredCommand.RaiseCanExecuteChanged();
        LoadMoreItemsCommand.RaiseCanExecuteChanged();
        LoadAllItemsCommand.RaiseCanExecuteChanged();
        ReEvaluateDeferredCommand.RaiseCanExecuteChanged();
    }

    private void RaiseSortPropertiesChanged()
    {
        RaisePropertyChanged(nameof(SortColumn));
        RaisePropertyChanged(nameof(SortDirection));
        RaisePropertyChanged(nameof(IsKeySorted));
        RaisePropertyChanged(nameof(IsValueSorted));
        RaisePropertyChanged(nameof(KeySortIconKind));
        RaisePropertyChanged(nameof(ValueSortIconKind));
    }

    public void RequestOpenEntry(PropertyEntry entry)
    {
        if (!entry.CanDrillIn)
        {
            return;
        }

        _explorer.OpenEntry(this, entry);
    }

    public void RequestInspectValueSource(PropertyEntry entry, Control? anchor = null)
    {
        if (!entry.CanInspectValueSource)
        {
            return;
        }

        ValueSourceInspectRequested?.Invoke(this, new ValueSourceInspectRequestEventArgs(entry, anchor));
    }

    internal void NotifyEntryValueSourceMutated()
    {
        if (_isDisposed)
        {
            return;
        }

        if (!_showUnsetProperties || _showOnlyExpressions || _showOnlyBindingErrors)
        {
            if (_editingEntries.Count > 0)
            {
                _hasDeferredStructuralRebuild = true;
            }
            else
            {
                RebuildVisibleEntries();
            }
        }
    }

    public void UpdateActiveDrillInHighlight(string? activeToken)
    {
        foreach (var entry in _allEntries)
        {
            entry.IsActiveDrillIn = activeToken is not null &&
                string.Equals(entry.GetPathToken(), activeToken, StringComparison.Ordinal);
        }
    }

    public double NameColumnWidth
    {
        get => _explorer.NameColumnWidth;
        set => _explorer.NameColumnWidth = value;
    }

    public void NotifyNameColumnWidthChanged()
    {
        RaisePropertyChanged(nameof(NameColumnWidth));
    }

    public double ValueColumnWidth
    {
        get => _explorer.ValueColumnWidth;
        set => _explorer.ValueColumnWidth = value;
    }

    public void NotifyValueColumnWidthChanged()
    {
        RaisePropertyChanged(nameof(ValueColumnWidth));
    }

    public void NotifyExplorerModeChanged()
    {
        RaisePropertyChanged(nameof(ShowPaneHeader));
        RaisePropertyChanged(nameof(ShowFilterBarCount));
    }

    public IReadOnlyList<(string Title, int Count, PropertyEntry FirstEntry)> GetVisibleGroups()
    {
        var groups = new List<(string Title, int Count, PropertyEntry FirstEntry)>();
        string? currentTitle = null;
        var currentCount = 0;
        PropertyEntry? firstEntry = null;

        foreach (var entry in VisibleEntries)
        {
            if (entry.IsFirstInGroup || !string.Equals(entry.GroupHeaderText, currentTitle, StringComparison.Ordinal))
            {
                if (currentTitle is not null && firstEntry is not null)
                {
                    groups.Add((currentTitle, currentCount, firstEntry));
                }

                currentTitle = entry.GroupHeaderText;
                currentCount = 1;
                firstEntry = entry;
            }
            else
            {
                currentCount++;
            }
        }

        if (currentTitle is not null && firstEntry is not null)
        {
            groups.Add((currentTitle, currentCount, firstEntry));
        }

        return groups;
    }

    public void RefreshPinnedStatesAndGroup()
    {
        foreach (var entry in _allEntries)
        {
            entry.IsPinned = _explorer.IsPinned(entry.Key);
        }

        RebuildVisibleEntries();
    }

    public void ForceRefresh()
    {
        if (_isDisposed)
        {
            return;
        }

        _refreshScheduler.CancelPending();
        _dirtyNames.Clear();
        _dirtyAvaloniaProperties.Clear();
        _hasPendingCollectionRebuild = false;

        if (PaneKind is PropertyPaneKind.Collection or PropertyPaneKind.Dictionary)
        {
            RebuildAllEntries();
            return;
        }

        foreach (var entry in _allEntries)
        {
            entry.RefreshValue();
        }

        RebuildVisibleEntries();
    }

    public void FlushPendingRefresh()
    {
        if (_isDisposed)
        {
            return;
        }

        _refreshScheduler.StopTimer();
        ProcessPendingRefreshes();
    }

    public void RebuildForOptionsChange()
    {
        if (_isDisposed)
        {
            return;
        }

        RebuildAllEntries();
    }

    public bool FocusAvaloniaProperty(AvaloniaProperty property)
    {
        if (IsShowingContainerElements)
        {
            ActiveContainerSection = ContainerViewSection.Properties;
        }

        var entry = _allEntries.FirstOrDefault(e => ReferenceEquals(e.AvaloniaProperty, property));
        if (entry is null)
        {
            return false;
        }

        if (!VisibleEntries.Contains(entry))
        {
            if (entry.IsUnset)
            {
                _showUnsetProperties = true;
                RaisePropertyChanged(nameof(ShowUnsetProperties));
                RaisePropertyChanged(nameof(UnsetIconKind));
            }

            if (entry.IsReadOnly && !_showReadOnlyProperties)
            {
                _showReadOnlyProperties = true;
                RaisePropertyChanged(nameof(ShowReadOnlyProperties));
            }

            if (entry.IsAttached && !_showAttachedProperties)
            {
                _showAttachedProperties = true;
                RaisePropertyChanged(nameof(ShowAttachedProperties));
            }

            if (_showOnlyModified && !entry.IsSessionModified)
            {
                _showOnlyModified = false;
                RaisePropertyChanged(nameof(ShowOnlyModified));
            }

            if (_showOnlyExpressions && !entry.HasActiveExpression)
            {
                _showOnlyExpressions = false;
                RaisePropertyChanged(nameof(ShowOnlyExpressions));
            }

            if (_showOnlyBindingErrors && !entry.HasBindingError)
            {
                _showOnlyBindingErrors = false;
                RaisePropertyChanged(nameof(ShowOnlyBindingErrors));
            }

            RaisePropertyChanged(nameof(HasCustomFilterOptions));
            ResetFilterOptionsCommand.RaiseCanExecuteChanged();

            if (Filter.HasActiveFilter)
            {
                Filter.FilterText = string.Empty;
            }

            RebuildVisibleEntries();
        }

        SelectedEntry = entry;
        ScrollToEntryRequested?.Invoke(this, entry);
        return true;
    }

    public string BuildEntryPath(PropertyEntry entry)
    {
        var segments = new List<PropertyPathSegment>(PathFromRoot.Count + 1);
        segments.AddRange(PathFromRoot);
        segments.Add(entry.ToPathSegment());
        return PropertyPathResolver.FormatPath(segments);
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        ClearAddDraft();
        _subscriptions.Dispose();
        _allEntries.Clear();
        VisibleEntries.Clear();
        _avaloniaEntryMap.Clear();
        _nameEntryMap.Clear();
    }

    private void SubscribeToTarget(object target)
    {
        if (target is AvaloniaObject avaloniaObject)
        {
            avaloniaObject.PropertyChanged += OnAvaloniaPropertyChanged;
            _subscriptions.Add(Disposable.Create(() => avaloniaObject.PropertyChanged -= OnAvaloniaPropertyChanged));
        }

        if (target is INotifyPropertyChanged notifyPropertyChanged)
        {
            notifyPropertyChanged.PropertyChanged += OnClrPropertyChanged;
            _subscriptions.Add(Disposable.Create(() => notifyPropertyChanged.PropertyChanged -= OnClrPropertyChanged));
        }

        if (target is INotifyCollectionChanged notifyCollectionChanged)
        {
            notifyCollectionChanged.CollectionChanged += OnCollectionChanged;
            _subscriptions.Add(Disposable.Create(() => notifyCollectionChanged.CollectionChanged -= OnCollectionChanged));
        }
    }

    private void OnAvaloniaPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (_isDisposed)
        {
            return;
        }

        _dirtyAvaloniaProperties.Add(e.Property);
        ScheduleRefresh();
    }

    private void OnClrPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        var propertyName = e.PropertyName;
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => QueueClrPropertyRefresh(propertyName), DispatcherPriority.Background);
            return;
        }

        QueueClrPropertyRefresh(propertyName);
    }

    private void QueueClrPropertyRefresh(string? propertyName)
    {
        if (_isDisposed)
        {
            return;
        }

        if (string.IsNullOrEmpty(propertyName))
        {
            foreach (var name in _nameEntryMap.Keys)
            {
                _dirtyNames.Add(name);
            }
        }
        else
        {
            _dirtyNames.Add(propertyName);
        }

        ScheduleRefresh();
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(QueueCollectionRefresh, DispatcherPriority.Background);
            return;
        }

        QueueCollectionRefresh();
    }

    private void QueueCollectionRefresh()
    {
        if (_isDisposed)
        {
            return;
        }

        _hasPendingCollectionRebuild = true;
        ScheduleRefresh();
    }

    private void ScheduleRefresh()
    {
        _refreshScheduler.Request();
    }

    public void BeginEditing(PropertyEntry entry)
    {
        if (_isDisposed)
        {
            return;
        }

        _editingEntries.Add(entry);
    }

    public void EndEditing(PropertyEntry entry)
    {
        if (!_editingEntries.Remove(entry) || _isDisposed)
        {
            return;
        }

        var needsRefresh = _deferredDirtyEntries.Remove(entry) ||
            (entry.AvaloniaProperty is { } ap && _dirtyAvaloniaProperties.Contains(ap)) ||
            _dirtyNames.Contains(entry.Name);

        if (needsRefresh)
        {
            var wasUnset = entry.IsUnset;
            var wasExpression = entry.HasActiveExpression;
            var wasBindingError = entry.HasBindingError;
            entry.RefreshValue();
            if ((wasUnset != entry.IsUnset && !_showUnsetProperties) ||
                (wasExpression != entry.HasActiveExpression && _showOnlyExpressions) ||
                (wasBindingError != entry.HasBindingError && _showOnlyBindingErrors))
            {
                _hasDeferredStructuralRebuild = true;
            }
        }

        if (_editingEntries.Count > 0)
        {
            return;
        }

        if (_hasPendingCollectionRebuild || _hasDeferredStructuralRebuild)
        {
            if (_refreshScheduler.IsHeld)
            {
                _refreshScheduler.Request();
                return;
            }

            if (_hasPendingCollectionRebuild)
            {
                ProcessPendingRefreshes();
            }
            else if (_hasDeferredStructuralRebuild)
            {
                _hasDeferredStructuralRebuild = false;
                RebuildVisibleEntries();
            }
        }
    }

    internal void ProcessPendingRefreshes()
    {
        if (_refreshScheduler.IsHeld)
        {
            return;
        }

        _refreshScheduler.CancelPending();

        if (_hasPendingCollectionRebuild)
        {
            if (_editingEntries.Count > 0)
            {
                return;
            }

            _hasPendingCollectionRebuild = false;
            _dirtyAvaloniaProperties.Clear();
            _dirtyNames.Clear();
            _deferredDirtyEntries.Clear();
            RebuildAllEntries();
            return;
        }

        var hadFilterImpact = false;
        if (_dirtyAvaloniaProperties.Count > 0)
        {
            var props = _dirtyAvaloniaProperties.ToList();
            _dirtyAvaloniaProperties.Clear();

            foreach (var prop in props)
            {
                if (_avaloniaEntryMap.TryGetValue(prop, out var entries))
                {
                    foreach (var entry in entries)
                    {
                        if (_editingEntries.Contains(entry))
                        {
                            _deferredDirtyEntries.Add(entry);
                            continue;
                        }

                        var wasUnset = entry.IsUnset;
                        var wasExpression = entry.HasActiveExpression;
                        var wasBindingError = entry.HasBindingError;
                        entry.RefreshValue();
                        if (wasUnset != entry.IsUnset ||
                            wasExpression != entry.HasActiveExpression ||
                            wasBindingError != entry.HasBindingError)
                        {
                            hadFilterImpact = true;
                        }
                    }
                }
            }
        }

        if (_dirtyNames.Count > 0)
        {
            var names = _dirtyNames.ToList();
            _dirtyNames.Clear();

            foreach (var name in names)
            {
                if (_nameEntryMap.TryGetValue(name, out var entries))
                {
                    foreach (var entry in entries)
                    {
                        if (_editingEntries.Contains(entry))
                        {
                            _deferredDirtyEntries.Add(entry);
                            continue;
                        }

                        entry.RefreshValue();
                    }
                }
            }
        }

        if (hadFilterImpact && (!_showUnsetProperties || _showOnlyExpressions || _showOnlyBindingErrors))
        {
            if (_editingEntries.Count > 0)
            {
                _hasDeferredStructuralRebuild = true;
            }
            else
            {
                RebuildVisibleEntries();
            }
        }
    }

    private void RebuildAllEntries()
    {
        _refreshScheduler.CancelPending();
        _hasPendingCollectionRebuild = false;
        _hasDeferredStructuralRebuild = false;
        _dirtyAvaloniaProperties.Clear();
        _dirtyNames.Clear();
        _deferredDirtyEntries.Clear();

        var previousKey = _selectedEntry?.Key;

        _allEntries.Clear();
        _avaloniaEntryMap.Clear();
        _nameEntryMap.Clear();

        var elementEntriesCount = 0;
        if (CollectionAdapter is not null)
        {
            PopulateContainerElements();
            elementEntriesCount = _allEntries.Count;
            PopulateObjectMembers(groupSuffix: CollectionAdapter.Kind == CollectionKind.Map ? "Dictionary " : "Collection ");
        }
        else
        {
            _loadedElementCount = 0;
            _totalCollectionCount = null;
            HasMoreItems = false;
            PopulateObjectMembers(groupSuffix: string.Empty);
        }

        if (_explorer.ShowImplementedInterfaces)
        {
            PopulateImplementedInterfaces();
        }

        _propertyCount = _allEntries.Count - elementEntriesCount;

        foreach (var entry in _allEntries)
        {
            entry.IsPinned = _explorer.IsPinned(entry.Key);

            if (entry.AvaloniaProperty is { } ap)
            {
                if (!_avaloniaEntryMap.TryGetValue(ap, out var list))
                {
                    list = [];
                    _avaloniaEntryMap[ap] = list;
                }

                list.Add(entry);
            }

            if (!_nameEntryMap.TryGetValue(entry.Name, out var byName))
            {
                byName = [];
                _nameEntryMap[entry.Name] = byName;
            }

            byName.Add(entry);
        }

        RebuildVisibleEntries(previousKey);
    }

    private void PopulateObjectMembers(string groupSuffix)
    {
        var avaloniaNames = new HashSet<string>(StringComparer.Ordinal);
        var avaloniaGroup = groupSuffix.Length > 0 ? $"{groupSuffix}Properties" : "Avalonia Properties";
        var attachedGroup = "Attached Properties";
        var clrGroup = groupSuffix.Length > 0 ? $"{groupSuffix}Properties" : "CLR Properties";
        var nonPublicGroup = "Non-Public Members";

        var avaloniaCallbacks = new PropertyEntryCallbacks(
            BuildEntryPath,
            _explorer.MutationRecorder,
            RequestOpenEntry,
            _explorer.TogglePin,
            CopyTextRequested: CopyToClipboard,
            InspectValueSourceRequested: e => RequestInspectValueSource(e),
            OnValueSourceMutated: NotifyEntryValueSourceMutated);
        var memberCallbacks = new PropertyEntryCallbacks(
            BuildEntryPath,
            _explorer.MutationRecorder,
            RequestOpenEntry,
            _explorer.TogglePin,
            CopyTextRequested: CopyToClipboard);

        if (Target is AvaloniaObject avaloniaObject)
        {
            var registered = AvaloniaPropertyRegistry.Instance.GetRegistered(avaloniaObject.GetType());
            foreach (var prop in registered.OrderBy(p => p.Name, StringComparer.Ordinal))
            {
                avaloniaNames.Add(prop.Name);
                var entry = new PropertyEntry(
                    Target,
                    new PropertyEntryDescriptor(
                        new PropertyEntryKey(PropertyEntryKind.Avalonia, $"{prop.OwnerType.Name}.{prop.Name}"),
                        PropertyEntryKind.Avalonia,
                        prop.Name,
                        avaloniaGroup,
                        prop.PropertyType,
                        prop.IsReadOnly,
                        IsNonPublic: false,
                        IsAttached: false,
                        AvaloniaProperty: prop,
                        RootTarget: _explorer.RootTarget),
                    avaloniaCallbacks);
                _allEntries.Add(entry);
            }

            var seenAttached = new HashSet<AvaloniaProperty>();
            var attached = AvaloniaPropertyRegistry.Instance.GetRegisteredAttached(avaloniaObject.GetType());
            foreach (var prop in attached.OrderBy(p => p.OwnerType.Name, StringComparer.Ordinal).ThenBy(p => p.Name, StringComparer.Ordinal))
            {
                if (!seenAttached.Add(prop))
                {
                    continue;
                }

                var displayName = $"{prop.OwnerType.Name}.{prop.Name}";
                var entry = new PropertyEntry(
                    Target,
                    new PropertyEntryDescriptor(
                        new PropertyEntryKey(PropertyEntryKind.Attached, displayName),
                        PropertyEntryKind.Attached,
                        displayName,
                        attachedGroup,
                        prop.PropertyType,
                        prop.IsReadOnly,
                        IsNonPublic: false,
                        IsAttached: true,
                        AvaloniaProperty: prop,
                        RootTarget: _explorer.RootTarget),
                    avaloniaCallbacks);
                _allEntries.Add(entry);
            }
        }

        var type = Target.GetType();
        var seenClrProperties = new HashSet<string>(StringComparer.Ordinal);
        foreach (var propInfo in type.GetProperties(MemberFlags).OrderBy(p => p.Name, StringComparer.Ordinal))
        {
            if (propInfo.GetIndexParameters().Length > 0)
            {
                continue;
            }

            if (propInfo.GetMethod is null)
            {
                continue;
            }

            if (!seenClrProperties.Add(propInfo.Name))
            {
                continue;
            }

            var isPublic = propInfo.GetMethod.IsPublic;
            if (isPublic && avaloniaNames.Contains(propInfo.Name))
            {
                continue;
            }

            var isReadOnly = propInfo.SetMethod is null || (!propInfo.SetMethod.IsPublic && isPublic);
            var entry = new PropertyEntry(
                Target,
                new PropertyEntryDescriptor(
                    new PropertyEntryKey(PropertyEntryKind.ClrProperty, propInfo.Name),
                    PropertyEntryKind.ClrProperty,
                    propInfo.Name,
                    isPublic ? clrGroup : nonPublicGroup,
                    propInfo.PropertyType,
                    isReadOnly,
                    IsNonPublic: !isPublic,
                    IsAttached: false,
                    PropertyInfo: propInfo,
                    RootTarget: _explorer.RootTarget),
                memberCallbacks);
            _allEntries.Add(entry);
        }

        var seenFields = new HashSet<string>(StringComparer.Ordinal);
        foreach (var fieldInfo in type.GetFields(MemberFlags).OrderBy(f => f.Name, StringComparer.Ordinal))
        {
            if (fieldInfo.Name.Contains('<', StringComparison.Ordinal))
            {
                continue;
            }

            if (!seenFields.Add(fieldInfo.Name))
            {
                continue;
            }

            var isPublic = fieldInfo.IsPublic;
            var entry = new PropertyEntry(
                Target,
                new PropertyEntryDescriptor(
                    new PropertyEntryKey(PropertyEntryKind.ClrField, fieldInfo.Name),
                    PropertyEntryKind.ClrField,
                    fieldInfo.Name,
                    isPublic ? clrGroup : nonPublicGroup,
                    fieldInfo.FieldType,
                    fieldInfo.IsInitOnly || fieldInfo.IsLiteral,
                    IsNonPublic: !isPublic,
                    IsAttached: false,
                    FieldInfo: fieldInfo,
                    RootTarget: _explorer.RootTarget),
                memberCallbacks);
            _allEntries.Add(entry);
        }
    }

    private void PopulateContainerElements()
    {
        if (CollectionAdapter is not { } adapter)
        {
            return;
        }

        CollectionPageResult page;
        CollectionCapabilities caps;
        try
        {
            page = adapter.ReadPage(_itemLoadLimit);
            caps = adapter.Capabilities;
        }
        catch (Exception ex)
        {
            _loadedElementCount = 0;
            _totalCollectionCount = null;
            HasMoreItems = false;
            MutationError = (ex.InnerException ?? ex).Message;
            return;
        }

        _loadedElementCount = page.Items.Count;
        _totalCollectionCount = page.TotalCount;
        HasMoreItems = page.HasMore;

        var isReadOnlyItem = !caps.HasFlag(CollectionCapabilities.CanReplace);
        var canRemove = caps.HasFlag(CollectionCapabilities.CanRemove);
        var canReorder = caps.HasFlag(CollectionCapabilities.CanReorder);
        var isMap = adapter.Kind == CollectionKind.Map;
        var isSet = adapter.Kind == CollectionKind.Set;
        var isIndexed = adapter.Kind is CollectionKind.Indexed or CollectionKind.Deferred;
        var total = page.TotalCount ?? page.Items.Count;

        var containerCallbacks = new PropertyEntryCallbacks(
            BuildEntryPath,
            _explorer.MutationRecorder,
            RequestOpenEntry,
            _explorer.TogglePin,
            RemoveRequested: canRemove
                ? isMap ? RemoveDictionaryEntry : RemoveCollectionItem
                : null,
            MoveRequested: canReorder ? MoveCollectionItem : null,
            CopyTextRequested: CopyToClipboard,
            InspectKeyRequested: isMap ? InspectDictionaryKey : null);

        for (var i = 0; i < page.Items.Count; i++)
        {
            var item = page.Items[i];
            var entryKind = isMap ? PropertyEntryKind.DictionaryEntry : PropertyEntryKind.CollectionItem;
            var keyId = item.Index is { } idx
                ? $"[{idx}]"
                : isSet
                    ? $"{item.KeyDisplay}#{i}"
                    : item.KeyDisplay;
            var groupName = isMap ? "Entries" : "Items";
            var entry = new PropertyEntry(
                Target,
                new PropertyEntryDescriptor(
                    new PropertyEntryKey(entryKind, keyId),
                    entryKind,
                    item.KeyDisplay,
                    groupName,
                    item.DeclaredValueType,
                    IsReadOnly: isReadOnlyItem,
                    IsNonPublic: false,
                    IsAttached: false,
                    InitialCollectionIndex: item.Index,
                    DictionaryKey: isMap ? item.Key : null,
                    RootTarget: _explorer.RootTarget,
                    HasSnapshotValue: adapter.Kind is CollectionKind.Deferred || (isSet && item.Index is null),
                    SnapshotValue: item.Value,
                    CollectionAdapter: adapter,
                    CollectionKey: item.Key,
                    ShowKeyColumn: !isSet,
                    IsMonospaceKey: isIndexed,
                    HasComplexKey: isMap && item.HasComplexKey),
                containerCallbacks)
            {
                CanMoveUp = canReorder && item.Index is > 0,
                CanMoveDown = canReorder && item.Index is { } curIdx && curIdx < total - 1,
            };
            _allEntries.Add(entry);
        }
    }

    private void InspectDictionaryKey(PropertyEntry entry)
    {
        if (entry.DictionaryKey is { } key)
        {
            _explorer.OpenAuxiliaryTarget(this, key, $"Key: {entry.Name}");
        }
    }

    private void PopulateImplementedInterfaces()
    {
        var interfaces = Target.GetType()
            .GetInterfaces()
            .OrderBy(i => i.Name, StringComparer.Ordinal)
            .ToList();

        var interfaceCallbacks = new PropertyEntryCallbacks(
            BuildEntryPath,
            _explorer.MutationRecorder,
            RequestOpenEntry,
            _explorer.TogglePin,
            CopyTextRequested: CopyToClipboard);

        foreach (var iface in interfaces)
        {
            var entry = new PropertyEntry(
                Target,
                new PropertyEntryDescriptor(
                    new PropertyEntryKey(PropertyEntryKind.InterfaceInfo, iface.FullName ?? iface.Name),
                    PropertyEntryKind.InterfaceInfo,
                    PropertyEntry.FormatTypeName(iface),
                    "Implemented Interfaces",
                    iface,
                    IsReadOnly: true,
                    IsNonPublic: false,
                    IsAttached: false,
                    StaticInterfaceName: iface.Namespace ?? string.Empty),
                interfaceCallbacks);
            _allEntries.Add(entry);
        }
    }

    private void ResetFilterOptions()
    {
        _showUnsetProperties = true;
        _showReadOnlyProperties = true;
        _showAttachedProperties = true;
        _showClrMembers = true;
        _showNonPublicMembers = false;
        _showOnlyModified = false;
        _showOnlyExpressions = false;
        _showOnlyBindingErrors = false;

        RaisePropertyChanged(nameof(ShowUnsetProperties));
        RaisePropertyChanged(nameof(ShowReadOnlyProperties));
        RaisePropertyChanged(nameof(ShowAttachedProperties));
        RaisePropertyChanged(nameof(ShowClrMembers));
        RaisePropertyChanged(nameof(ShowNonPublicMembers));
        RaisePropertyChanged(nameof(ShowOnlyModified));
        RaisePropertyChanged(nameof(ShowOnlyExpressions));
        RaisePropertyChanged(nameof(ShowOnlyBindingErrors));
        RaisePropertyChanged(nameof(UnsetIconKind));
        RaisePropertyChanged(nameof(HasCustomFilterOptions));
        ResetFilterOptionsCommand.RaiseCanExecuteChanged();
        RebuildVisibleEntries();
    }

    private void RebuildVisibleEntries(PropertyEntryKey? preserveKey = null)
    {
        _hasDeferredStructuralRebuild = false;
        var keyToPreserve = preserveKey ?? _selectedEntry?.Key;
        var visible = new List<PropertyEntry>(_allEntries.Count);

        if (IsShowingContainerElements)
        {
            var elements = new List<PropertyEntry>();
            var isReorderBlocked = _sortDirection != ContainerSortDirection.None || Filter.HasActiveFilter;
            foreach (var entry in _allEntries)
            {
                if (entry.Kind is not (PropertyEntryKind.CollectionItem or PropertyEntryKind.DictionaryEntry))
                {
                    continue;
                }

                if (Filter.HasActiveFilter && !Filter.Matches(entry.SearchText))
                {
                    continue;
                }

                entry.IsReorderBlockedByView = isReorderBlocked;
                elements.Add(entry);
            }

            SortContainerEntries(elements);

            for (var i = 0; i < elements.Count; i++)
            {
                var entry = elements[i];
                entry.IsFirstInGroup = false;
                entry.ShowGroupHeader = false;
                entry.IsFirstVisibleGroup = false;
                entry.IsAlternateRow = (i & 1) == 1;
                entry.GroupHeaderText = ElementsTabLabel;
                visible.Add(entry);
            }
        }
        else
        {
            var pinned = new List<PropertyEntry>();
            var avalonia = new List<PropertyEntry>();
            var attached = new List<PropertyEntry>();
            var clr = new List<PropertyEntry>();
            var nonPublic = new List<PropertyEntry>();
            var interfaces = new List<PropertyEntry>();

            foreach (var entry in _allEntries)
            {
                if (entry.Kind is PropertyEntryKind.CollectionItem or PropertyEntryKind.DictionaryEntry)
                {
                    continue;
                }

                if (entry.IsNonPublic && !_showNonPublicMembers)
                {
                    continue;
                }

                if (entry.IsAttached && !_showAttachedProperties)
                {
                    continue;
                }

                if (entry.IsUnset && !_showUnsetProperties && !entry.IsPinned)
                {
                    continue;
                }

                if (entry.IsReadOnly &&
                    !_showReadOnlyProperties &&
                    entry is { IsPinned: false, Kind: PropertyEntryKind.Avalonia or PropertyEntryKind.ClrProperty or PropertyEntryKind.ClrField })
                {
                    continue;
                }

                if (!_showClrMembers &&
                    entry is { IsPinned: false, Kind: PropertyEntryKind.ClrProperty or PropertyEntryKind.ClrField })
                {
                    continue;
                }

                if (_showOnlyModified && !entry.IsSessionModified)
                {
                    continue;
                }

                if (_showOnlyExpressions && !entry.HasActiveExpression)
                {
                    continue;
                }

                if (_showOnlyBindingErrors && !entry.HasBindingError)
                {
                    continue;
                }

                if (Filter.HasActiveFilter && !Filter.Matches(entry.SearchText))
                {
                    continue;
                }

                if (entry.IsPinned)
                {
                    pinned.Add(entry);
                }
                else if (entry.Kind == PropertyEntryKind.Avalonia)
                {
                    avalonia.Add(entry);
                }
                else if (entry.Kind == PropertyEntryKind.Attached)
                {
                    attached.Add(entry);
                }
                else if (entry.IsNonPublic)
                {
                    nonPublic.Add(entry);
                }
                else if (entry.Kind == PropertyEntryKind.InterfaceInfo)
                {
                    interfaces.Add(entry);
                }
                else
                {
                    clr.Add(entry);
                }
            }

            AppendGroup(visible, pinned, "Pinned");
            AppendGroup(visible, avalonia, IsContainerPane ? "Collection Properties" : "Avalonia Properties");
            AppendGroup(visible, attached, "Attached Properties");
            AppendGroup(visible, clr, IsContainerPane ? "Properties" : "CLR Properties");
            AppendGroup(visible, nonPublic, "Non-Public Members");
            AppendGroup(visible, interfaces, "Implemented Interfaces");
        }

        VisibleEntries.ReplaceAll(visible);

        RaisePropertyChanged(nameof(VisibleCount));
        RaisePropertyChanged(nameof(TotalCount));
        RaisePropertyChanged(nameof(CountText));
        RaisePropertyChanged(nameof(UnsetIconKind));
        if (IsContainerPane)
        {
            RaiseContainerViewStateChanged();
        }

        // Restore visual highlight ONLY — SelectedEntry setter has zero navigation side effects.
        SelectedEntry = keyToPreserve is { } key
            ? VisibleEntries.FirstOrDefault(e => e.Key == key)
            : null;
    }

    private void SortContainerEntries(List<PropertyEntry> elements)
    {
        if (_sortColumn == ContainerSortColumn.None || _sortDirection == ContainerSortDirection.None || elements.Count <= 1)
        {
            return;
        }

        var sign = _sortDirection == ContainerSortDirection.Descending ? -1 : 1;
        var kind = CollectionAdapter?.Kind ?? CollectionKind.Indexed;
        try
        {
            elements.Sort((a, b) =>
            {
                int cmp;
                if (_sortColumn == ContainerSortColumn.Key)
                {
                    if (kind is CollectionKind.Indexed or CollectionKind.Deferred)
                    {
                        cmp = (a.CollectionIndex ?? 0).CompareTo(b.CollectionIndex ?? 0);
                    }
                    else if (kind == CollectionKind.Set)
                    {
                        cmp = CompareDynamicValues(a.Value, a.SummaryText, b.Value, b.SummaryText);
                    }
                    else
                    {
                        cmp = CompareDynamicValues(a.DictionaryKey, a.Name, b.DictionaryKey, b.Name);
                    }
                }
                else
                {
                    cmp = CompareDynamicValues(a.Value, a.SummaryText, b.Value, b.SummaryText);
                }

                if (cmp != 0)
                {
                    return cmp * sign;
                }

                return string.Compare(a.Key.Identifier, b.Key.Identifier, StringComparison.Ordinal);
            });
        }
        catch (ArgumentException)
        {
            // Fallback for host types whose own IComparable.CompareTo violates strict weak ordering.
            elements.Sort((a, b) =>
            {
                var leftText = _sortColumn == ContainerSortColumn.Key ? a.Name : a.SummaryText;
                var rightText = _sortColumn == ContainerSortColumn.Key ? b.Name : b.SummaryText;
                var cmp = string.Compare(leftText, rightText, StringComparison.OrdinalIgnoreCase);
                return cmp != 0
                    ? cmp * sign
                    : string.Compare(a.Key.Identifier, b.Key.Identifier, StringComparison.Ordinal);
            });
        }
    }

    private static int CompareDynamicValues(object? left, string leftText, object? right, string rightText)
    {
        if (ReferenceEquals(left, right))
        {
            return 0;
        }

        if (left is null)
        {
            return -1;
        }

        if (right is null)
        {
            return 1;
        }

        var leftType = left.GetType();
        var rightType = right.GetType();
        if (leftType != rightType)
        {
            var typeCompare = string.Compare(
                leftType.FullName ?? leftType.Name,
                rightType.FullName ?? rightType.Name,
                StringComparison.Ordinal);
            if (typeCompare != 0)
            {
                return typeCompare;
            }

            return string.Compare(
                leftType.AssemblyQualifiedName ?? leftType.Name,
                rightType.AssemblyQualifiedName ?? rightType.Name,
                StringComparison.Ordinal);
        }

        if (left is IComparable comparable)
        {
            try
            {
                return comparable.CompareTo(right);
            }
            catch
            {
                // Fall back to formatted text comparison.
            }
        }

        return string.Compare(leftText, rightText, StringComparison.OrdinalIgnoreCase);
    }

    private static bool SafeHasCapability(ICollectionAdapter? adapter, CollectionCapabilities capability)
    {
        if (adapter is null)
        {
            return false;
        }

        try
        {
            return adapter.Capabilities.HasFlag(capability);
        }
        catch
        {
            return false;
        }
    }

    private static void AppendGroup(List<PropertyEntry> destination, List<PropertyEntry> entries, string header)
    {
        var isFirstVisibleGroup = destination.Count == 0;
        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            entry.IsFirstInGroup = i == 0;
            entry.ShowGroupHeader = i == 0;
            entry.IsFirstVisibleGroup = i == 0 && isFirstVisibleGroup;
            entry.IsAlternateRow = (i & 1) == 1;
            entry.GroupHeaderText = header;
            destination.Add(entry);
        }
    }

    private void OnMutationEntriesChanged(object? sender, EventArgs e)
    {
        if (_isDisposed)
        {
            return;
        }

        if (IsContainerPane &&
            !_isApplyingContainerMutation &&
            CollectionAdapter is { Kind: not CollectionKind.Deferred } adapter)
        {
            int? currentCount = null;
            try
            {
                currentCount = adapter.Count;
            }
            catch
            {
                // Ignore exotic collection count errors during external change notifications.
            }

            if (currentCount != _totalCollectionCount)
            {
                if (_editingEntries.Count > 0)
                {
                    _hasPendingCollectionRebuild = true;
                }
                else
                {
                    RebuildAllEntries();
                    return;
                }
            }
        }

        var needsRebuild = false;
        foreach (var entry in _allEntries)
        {
            var wasModified = entry.IsSessionModified;
            var wasUnset = entry.IsUnset;
            var wasExpression = entry.HasActiveExpression;
            var wasBindingError = entry.HasBindingError;
            entry.SyncSessionModifiedState();
            if (wasModified || entry.IsSessionModified)
            {
                if (_editingEntries.Contains(entry))
                {
                    _deferredDirtyEntries.Add(entry);
                }
                else
                {
                    entry.RefreshValue();
                }
            }

            if ((_showOnlyModified && wasModified != entry.IsSessionModified) ||
                (!_showUnsetProperties && wasUnset != entry.IsUnset) ||
                (_showOnlyExpressions && wasExpression != entry.HasActiveExpression) ||
                (_showOnlyBindingErrors && wasBindingError != entry.HasBindingError))
            {
                needsRebuild = true;
            }
        }

        if (needsRebuild)
        {
            if (_editingEntries.Count > 0)
            {
                _hasDeferredStructuralRebuild = true;
            }
            else
            {
                RebuildVisibleEntries();
            }
        }
    }

    private void OnFilterChanged(object? sender, EventArgs e)
    {
        RebuildVisibleEntries();
    }

    public bool TryAddItem()
    {
        if (CollectionAdapter is not { } adapter || !CanAddItem)
        {
            return false;
        }

        _isApplyingContainerMutation = true;
        try
        {
            object? key = null;
            if (adapter.Kind == CollectionKind.Map)
            {
                var keyText = _newDictionaryKeyText.Trim();
                var keyType = adapter.KeyType ?? typeof(string);
                var effectiveKeyType = Nullable.GetUnderlyingType(keyType) ?? keyType;
                if ((effectiveKeyType == typeof(string) || effectiveKeyType == typeof(object)) && string.IsNullOrEmpty(keyText))
                {
                    MutationError = "Dictionary key cannot be empty.";
                    return false;
                }

                if (!TypeInstantiationCatalog.TryCreateFromText(keyType, keyText, out key, out var keyError))
                {
                    MutationError = keyError ?? "Invalid key value.";
                    return false;
                }
            }

            object? newValue;
            var targetType = _selectedAddType?.Type ?? ElementType;
            if (ShowDraftValueEditor && _draftValueEntry is not null)
            {
                newValue = _draftValueEntry.Value;
            }
            else if (!string.IsNullOrWhiteSpace(_newItemText))
            {
                if (!TypeInstantiationCatalog.TryCreateFromText(targetType, _newItemText, out newValue, out var parseError))
                {
                    MutationError = parseError;
                    return false;
                }
            }
            else if (_isDraftValueDirty && _draftValueEntry is not null)
            {
                newValue = _draftValueEntry.Value;
            }
            else if (_selectedAddType is { } option)
            {
                newValue = option.Factory();
            }
            else
            {
                newValue = _draftValueEntry?.Value;
            }

            if (!adapter.TryAdd(key, newValue, out var addedKeyOrIndex, out var addError))
            {
                MutationError = addError;
                return false;
            }

            MutationError = null;
            NewDictionaryKeyText = string.Empty;
            NewItemText = string.Empty;
            _isDraftValueDirty = false;

            if (adapter.Kind == CollectionKind.Map && addedKeyOrIndex is not null)
            {
                var keyDisplay = CollectionAdapterRegistry.FormatKeyDisplay(addedKeyOrIndex);
                _explorer.MutationRecorder.RecordMutation(
                    new PropertyMutationRecord(
                        Target,
                        $"{PropertyPathResolver.FormatPath(PathFromRoot)}{PropertyPathResolver.FormatDictionaryKeyToken(addedKeyOrIndex)}",
                        keyDisplay,
                        null,
                        null,
                        newValue,
                        DateTimeOffset.Now,
                        RootTarget: _explorer.RootTarget,
                        EntryKind: PropertyEntryKind.DictionaryEntry,
                        MutationKind: PropertyMutationKind.DictionaryAdd,
                        DictionaryKey: addedKeyOrIndex));

                if (adapter.Count is { } count && count > _itemLoadLimit && (!HasMoreItems || count <= MaxLoadAllCount))
                {
                    _itemLoadLimit = count;
                }

                RebuildAllEntries(new PropertyEntryKey(PropertyEntryKind.DictionaryEntry, keyDisplay));
            }
            else
            {
                var addedIndex = addedKeyOrIndex as int? ?? ((adapter.Count ?? 1) - 1);
                if (adapter.Count is { } count && count > _itemLoadLimit && (!HasMoreItems || count <= MaxLoadAllCount))
                {
                    _itemLoadLimit = count;
                }

                _explorer.MutationRecorder.RecordMutation(
                    new PropertyMutationRecord(
                        Target,
                        PropertyPathResolver.FormatPath(PathFromRoot),
                        adapter.Kind == CollectionKind.Set ? "Add" : $"Add[{addedIndex}]",
                        null,
                        null,
                        newValue,
                        DateTimeOffset.Now,
                        RootTarget: _explorer.RootTarget,
                        EntryKind: PropertyEntryKind.CollectionItem,
                        MutationKind: PropertyMutationKind.CollectionAdd));

                RebuildAllEntries(adapter.Kind == CollectionKind.Indexed
                    ? new PropertyEntryKey(PropertyEntryKind.CollectionItem, $"[{addedIndex}]")
                    : null);
            }

            ItemAdded?.Invoke(this, EventArgs.Empty);
            return true;
        }
        catch (Exception ex)
        {
            MutationError = (ex.InnerException ?? ex).Message;
            return false;
        }
        finally
        {
            _isApplyingContainerMutation = false;
        }
    }

    private void RemoveCollectionItem(PropertyEntry entry)
    {
        if (CollectionAdapter is not { } adapter || !adapter.Capabilities.HasFlag(CollectionCapabilities.CanRemove))
        {
            return;
        }

        var keyOrIndex = entry.CollectionIndex is { } idx ? idx : entry.CollectionKey;
        if (keyOrIndex is null && !(adapter.Kind == CollectionKind.Set && entry.CollectionIndex is null))
        {
            return;
        }

        _isApplyingContainerMutation = true;
        try
        {
            if (!adapter.TryRemove(keyOrIndex, out var oldValue, out var removeError))
            {
                MutationError = removeError;
                return;
            }

            MutationError = null;
            _explorer.MutationRecorder.RecordMutation(
                new PropertyMutationRecord(
                    Target,
                    entry.GetCanonicalPath(),
                    entry.CollectionIndex is { } removeIdx ? $"Remove[{removeIdx}]" : $"Remove({entry.Name})",
                    null,
                    oldValue,
                    null,
                    DateTimeOffset.Now,
                    RootTarget: _explorer.RootTarget,
                    EntryKind: PropertyEntryKind.CollectionItem,
                    MutationKind: PropertyMutationKind.CollectionRemove));

            RebuildAllEntries();
        }
        catch (Exception ex)
        {
            MutationError = (ex.InnerException ?? ex).Message;
        }
        finally
        {
            _isApplyingContainerMutation = false;
        }
    }

    private void MoveCollectionItem(PropertyEntry entry, int delta)
    {
        if (entry.CollectionIndex is not { } index)
        {
            return;
        }

        MoveCollectionItemTo(entry, index + delta);
    }

    public bool MoveCollectionItemTo(PropertyEntry entry, int targetIndex)
    {
        if (CollectionAdapter is not { } adapter ||
            !adapter.Capabilities.HasFlag(CollectionCapabilities.CanReorder) ||
            entry.CollectionIndex is not { } fromIndex ||
            _sortDirection != ContainerSortDirection.None ||
            Filter.HasActiveFilter ||
            fromIndex == targetIndex ||
            targetIndex < 0 ||
            (adapter.Count is { } count && targetIndex >= count))
        {
            return false;
        }

        _isApplyingContainerMutation = true;
        try
        {
            if (!adapter.TryMove(fromIndex, targetIndex, out var moveError))
            {
                MutationError = moveError;
                return false;
            }

            MutationError = null;
            _explorer.MutationRecorder.RecordMutation(
                new PropertyMutationRecord(
                    Target,
                    entry.GetCanonicalPath(),
                    $"Move[{fromIndex}->{targetIndex}]",
                    null,
                    fromIndex,
                    targetIndex,
                    DateTimeOffset.Now,
                    RootTarget: _explorer.RootTarget,
                    EntryKind: PropertyEntryKind.CollectionItem,
                    MutationKind: PropertyMutationKind.CollectionMove));

            RebuildAllEntries(new PropertyEntryKey(PropertyEntryKind.CollectionItem, $"[{targetIndex}]"));
            return true;
        }
        catch (Exception ex)
        {
            MutationError = (ex.InnerException ?? ex).Message;
            return false;
        }
        finally
        {
            _isApplyingContainerMutation = false;
        }
    }

    private void RebuildAllEntries(PropertyEntryKey? selectKey)
    {
        RebuildAllEntries();
        if (selectKey is { } key)
        {
            SelectedEntry = VisibleEntries.FirstOrDefault(e => e.Key == key);
        }
    }

    private void RemoveDictionaryEntry(PropertyEntry entry)
    {
        if (CollectionAdapter is not { Kind: CollectionKind.Map } adapter ||
            !adapter.Capabilities.HasFlag(CollectionCapabilities.CanRemove) ||
            entry.DictionaryKey is not { } key)
        {
            return;
        }

        _isApplyingContainerMutation = true;
        try
        {
            if (!adapter.TryRemove(key, out var oldValue, out var removeError))
            {
                MutationError = removeError;
                return;
            }

            MutationError = null;
            _explorer.MutationRecorder.RecordMutation(
                new PropertyMutationRecord(
                    Target,
                    entry.GetCanonicalPath(),
                    entry.Name,
                    null,
                    oldValue,
                    null,
                    DateTimeOffset.Now,
                    RootTarget: _explorer.RootTarget,
                    EntryKind: PropertyEntryKind.DictionaryEntry,
                    MutationKind: PropertyMutationKind.DictionaryRemove,
                    DictionaryKey: key));

            RebuildAllEntries();
        }
        catch (Exception ex)
        {
            MutationError = (ex.InnerException ?? ex).Message;
        }
        finally
        {
            _isApplyingContainerMutation = false;
        }
    }

    private void CopyToClipboard(string text)
    {
        if (_explorer.ClipboardProvider?.Invoke() is { } clipboard && !string.IsNullOrEmpty(text))
        {
            clipboard.SetTextAsync(text).Detach("Failed to copy property value to clipboard.");
        }
    }

    private sealed class DraftValueBox
    {
        public object? Value { get; set; }
    }
}
