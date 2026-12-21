using System.Collections;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Reflection;
using System.Windows.Input;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using OpenDevTools.Avalonia.Common;
using OpenDevTools.Avalonia.Controls;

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
    bool ShowOnlyModified = false)
{
    public static PropertyPaneFilterState Default { get; } = new(FilterMatcherState.Default);

    public PropertyPaneFilterState ForChildPane() => this with { Filter = Filter.WithoutText() };
}

internal sealed class PropertyPaneViewModel : ObservableObject, IDisposable
{
    private const BindingFlags MemberFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private readonly PropertiesExplorerViewModel _explorer;
    private readonly CompositeDisposable _subscriptions = new();
    private readonly List<PropertyEntry> _allEntries = [];
    private readonly Dictionary<AvaloniaProperty, List<PropertyEntry>> _avaloniaEntryMap = [];
    private readonly Dictionary<string, List<PropertyEntry>> _nameEntryMap = new(StringComparer.Ordinal);
    private readonly HashSet<string> _dirtyNames = new(StringComparer.Ordinal);
    private readonly HashSet<AvaloniaProperty> _dirtyAvaloniaProperties = [];
    private readonly DispatcherTimer _refreshTimer;

    private bool _hasPendingCollectionRebuild;
    private bool _isDisposed;
    private PropertyEntry? _selectedEntry;
    private bool _showUnsetProperties = true;
    private bool _showReadOnlyProperties = true;
    private bool _showNonPublicMembers;
    private bool _showAttachedProperties = true;
    private bool _showClrMembers = true;
    private bool _showOnlyModified;
    private string _newItemText = string.Empty;
    private string _newDictionaryKeyText = string.Empty;
    private InstantiableTypeOption? _selectedAddType;
    private string? _mutationError;
    private bool _isCloseable;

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
            Filter.ApplyState(initialFilterState.Filter, notify: false);
        }

        Filter.FilterChanged += OnFilterChanged;
        _subscriptions.Add(Disposable.Create(() => Filter.FilterChanged -= OnFilterChanged));

        PaneKind = DetectPaneKind(target, out var isReadOnlyCollection, out var itemType);
        IsReadOnlyCollection = isReadOnlyCollection;
        ElementType = itemType;
        AddableTypes = PaneKind is PropertyPaneKind.Collection or PropertyPaneKind.Dictionary
            ? TypeInstantiationCatalog.GetOptionsFor(itemType)
            : [];
        _selectedAddType = AddableTypes.Count > 0 ? AddableTypes[0] : null;

        CloseCommand = new RelayCommand(() => _explorer.CloseFrame(this), () => IsCloseable);
        ForceRefreshCommand = new RelayCommand(ForceRefresh);
        AddCollectionItemCommand = new RelayCommand(AddCollectionItem, () => CanAddCollectionItem);
        AddDictionaryEntryCommand = new RelayCommand(AddDictionaryEntry, () => CanAddDictionaryEntry);
        ToggleUnsetCommand = new RelayCommand(() => ShowUnsetProperties = !ShowUnsetProperties);
        ToggleNonPublicCommand = new RelayCommand(() => ShowNonPublicMembers = !ShowNonPublicMembers);
        ToggleAttachedCommand = new RelayCommand(() => ShowAttachedProperties = !ShowAttachedProperties);
        ResetFilterOptionsCommand = new RelayCommand(ResetFilterOptions, () => HasCustomFilterOptions);

        _refreshTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(80),
        };
        _refreshTimer.Tick += OnRefreshTimerTick;
        _subscriptions.Add(Disposable.Create(() =>
        {
            _refreshTimer.Stop();
            _refreshTimer.Tick -= OnRefreshTimerTick;
        }));

        SubscribeToTarget(target);
        _explorer.MutationRecorder.EntriesChanged += OnMutationEntriesChanged;
        _subscriptions.Add(Disposable.Create(() => _explorer.MutationRecorder.EntriesChanged -= OnMutationEntriesChanged));
        RebuildAllEntries();
    }

    public object Target { get; }

    public PropertyPathSegment Segment { get; }

    public IReadOnlyList<PropertyPathSegment> PathFromRoot { get; }

    public PropertyPaneKind PaneKind { get; }

    public Type ElementType { get; }

    public bool IsReadOnlyCollection { get; }

    public bool IsCollectionPane => PaneKind == PropertyPaneKind.Collection;

    public bool IsDictionaryPane => PaneKind == PropertyPaneKind.Dictionary;

    public bool CanAddCollectionItem => PaneKind == PropertyPaneKind.Collection && !IsReadOnlyCollection;

    public bool CanAddDictionaryEntry => PaneKind == PropertyPaneKind.Dictionary && !IsReadOnlyCollection;

    public bool ShowAddBar => CanAddCollectionItem || CanAddDictionaryEntry;

    public bool ShowReadOnlyBadge => PaneKind is PropertyPaneKind.Collection or PropertyPaneKind.Dictionary && IsReadOnlyCollection;

    public bool ShowPaneHeader => _explorer.IsColumnsMode;

    public bool HasCustomFilterOptions =>
        !ShowUnsetProperties ||
        !ShowReadOnlyProperties ||
        !ShowAttachedProperties ||
        !ShowClrMembers ||
        ShowNonPublicMembers ||
        ShowOnlyModified;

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
            _showOnlyModified);
    }

    public ObservableCollection<PropertyEntry> VisibleEntries { get; } = [];

    public IReadOnlyList<InstantiableTypeOption> AddableTypes { get; }

    public InstantiableTypeOption? SelectedAddType
    {
        get => _selectedAddType;
        set => SetProperty(ref _selectedAddType, value);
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

    public string CountText => VisibleCount == TotalCount ? $"{TotalCount}" : $"{VisibleCount}/{TotalCount}";

    public DevIconKind UnsetIconKind => _showUnsetProperties ? DevIconKind.Eye : DevIconKind.EyeOff;

    public RelayCommand CloseCommand { get; }

    public ICommand ForceRefreshCommand { get; }

    public RelayCommand ResetFilterOptionsCommand { get; }

    public RelayCommand AddCollectionItemCommand { get; }

    public RelayCommand AddDictionaryEntryCommand { get; }

    public ICommand ToggleUnsetCommand { get; }

    public ICommand ToggleNonPublicCommand { get; }

    public ICommand ToggleAttachedCommand { get; }

    public event EventHandler<PropertyEntry>? ScrollToEntryRequested;

    public void RequestOpenEntry(PropertyEntry entry)
    {
        if (!entry.CanDrillIn)
        {
            return;
        }

        _explorer.OpenEntry(this, entry);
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

        _refreshTimer.Stop();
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

        _refreshTimer.Stop();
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
        if (_isDisposed)
        {
            return;
        }

        if (string.IsNullOrEmpty(e.PropertyName))
        {
            foreach (var name in _nameEntryMap.Keys)
            {
                _dirtyNames.Add(name);
            }
        }
        else
        {
            _dirtyNames.Add(e.PropertyName);
        }

        ScheduleRefresh();
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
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
        if (!_refreshTimer.IsEnabled)
        {
            _refreshTimer.Start();
        }
    }

    private void OnRefreshTimerTick(object? sender, EventArgs e)
    {
        _refreshTimer.Stop();
        ProcessPendingRefreshes();
    }

    private void ProcessPendingRefreshes()
    {
        if (_hasPendingCollectionRebuild)
        {
            _hasPendingCollectionRebuild = false;
            _dirtyAvaloniaProperties.Clear();
            _dirtyNames.Clear();
            RebuildAllEntries();
            return;
        }

        var hadUnsetToggleImpact = false;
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
                        var wasUnset = entry.IsUnset;
                        entry.RefreshValue();
                        if (wasUnset != entry.IsUnset)
                        {
                            hadUnsetToggleImpact = true;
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
                        entry.RefreshValue();
                    }
                }
            }
        }

        if (hadUnsetToggleImpact && !_showUnsetProperties)
        {
            RebuildVisibleEntries();
        }
    }

    private void RebuildAllEntries()
    {
        var previousKey = _selectedEntry?.Key;

        _allEntries.Clear();
        _avaloniaEntryMap.Clear();
        _nameEntryMap.Clear();

        switch (PaneKind)
        {
            case PropertyPaneKind.Collection:
                PopulateCollectionItems();
                PopulateObjectMembers(groupSuffix: "Collection ");
                break;
            case PropertyPaneKind.Dictionary:
                PopulateDictionaryEntries();
                PopulateObjectMembers(groupSuffix: "Dictionary ");
                break;
            default:
                PopulateObjectMembers(groupSuffix: string.Empty);
                break;
        }

        if (_explorer.ShowImplementedInterfaces)
        {
            PopulateImplementedInterfaces();
        }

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

        if (Target is AvaloniaObject avaloniaObject)
        {
            var registered = AvaloniaPropertyRegistry.Instance.GetRegistered(avaloniaObject.GetType());
            foreach (var prop in registered.OrderBy(p => p.Name, StringComparer.Ordinal))
            {
                avaloniaNames.Add(prop.Name);
                var entry = new PropertyEntry(
                    Target,
                    new PropertyEntryKey(PropertyEntryKind.Avalonia, $"{prop.OwnerType.Name}.{prop.Name}"),
                    PropertyEntryKind.Avalonia,
                    prop.Name,
                    avaloniaGroup,
                    prop.PropertyType,
                    prop.IsReadOnly,
                    isNonPublic: false,
                    isAttached: false,
                    BuildEntryPath,
                    _explorer.MutationRecorder,
                    RequestOpenEntry,
                    _explorer.TogglePin,
                    copyTextRequested: CopyToClipboard,
                    avaloniaProperty: prop,
                    rootTarget: _explorer.RootTarget);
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
                    new PropertyEntryKey(PropertyEntryKind.Attached, displayName),
                    PropertyEntryKind.Attached,
                    displayName,
                    attachedGroup,
                    prop.PropertyType,
                    prop.IsReadOnly,
                    isNonPublic: false,
                    isAttached: true,
                    BuildEntryPath,
                    _explorer.MutationRecorder,
                    RequestOpenEntry,
                    _explorer.TogglePin,
                    copyTextRequested: CopyToClipboard,
                    avaloniaProperty: prop,
                    rootTarget: _explorer.RootTarget);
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
                new PropertyEntryKey(PropertyEntryKind.ClrProperty, propInfo.Name),
                PropertyEntryKind.ClrProperty,
                propInfo.Name,
                isPublic ? clrGroup : nonPublicGroup,
                propInfo.PropertyType,
                isReadOnly,
                isNonPublic: !isPublic,
                isAttached: false,
                BuildEntryPath,
                _explorer.MutationRecorder,
                RequestOpenEntry,
                _explorer.TogglePin,
                copyTextRequested: CopyToClipboard,
                propertyInfo: propInfo,
                rootTarget: _explorer.RootTarget);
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
                new PropertyEntryKey(PropertyEntryKind.ClrField, fieldInfo.Name),
                PropertyEntryKind.ClrField,
                fieldInfo.Name,
                isPublic ? clrGroup : nonPublicGroup,
                fieldInfo.FieldType,
                fieldInfo.IsInitOnly || fieldInfo.IsLiteral,
                isNonPublic: !isPublic,
                isAttached: false,
                BuildEntryPath,
                _explorer.MutationRecorder,
                RequestOpenEntry,
                _explorer.TogglePin,
                copyTextRequested: CopyToClipboard,
                fieldInfo: fieldInfo,
                rootTarget: _explorer.RootTarget);
            _allEntries.Add(entry);
        }
    }

    private void PopulateCollectionItems()
    {
        if (Target is IList list)
        {
            var canMutate = !IsReadOnlyCollection;
            for (var i = 0; i < list.Count; i++)
            {
                var item = list[i];
                var itemType = item?.GetType() ?? ElementType;
                var entry = new PropertyEntry(
                    Target,
                    new PropertyEntryKey(PropertyEntryKind.CollectionItem, $"[{i}]"),
                    PropertyEntryKind.CollectionItem,
                    $"[{i}]",
                    "Items",
                    itemType,
                    isReadOnly: !canMutate,
                    isNonPublic: false,
                    isAttached: false,
                    BuildEntryPath,
                    _explorer.MutationRecorder,
                    RequestOpenEntry,
                    _explorer.TogglePin,
                    removeRequested: canMutate ? RemoveCollectionItem : null,
                    moveRequested: canMutate ? MoveCollectionItem : null,
                    copyTextRequested: CopyToClipboard,
                    collectionIndex: i,
                    rootTarget: _explorer.RootTarget)
                {
                    CanMoveUp = canMutate && i > 0,
                    CanMoveDown = canMutate && i < list.Count - 1,
                };
                _allEntries.Add(entry);
            }

            return;
        }

        if (Target is IEnumerable enumerable and not string)
        {
            var index = 0;
            foreach (var item in enumerable)
            {
                var captured = item;
                var itemType = captured?.GetType() ?? ElementType;
                var entry = new PropertyEntry(
                    Target,
                    new PropertyEntryKey(PropertyEntryKind.CollectionItem, $"[{index}]"),
                    PropertyEntryKind.CollectionItem,
                    $"[{index}]",
                    "Items",
                    itemType,
                    isReadOnly: true,
                    isNonPublic: false,
                    isAttached: false,
                    BuildEntryPath,
                    _explorer.MutationRecorder,
                    RequestOpenEntry,
                    _explorer.TogglePin,
                    copyTextRequested: CopyToClipboard,
                    collectionIndex: index,
                    rootTarget: _explorer.RootTarget,
                    hasSnapshotValue: true,
                    snapshotValue: captured);
                _allEntries.Add(entry);
                index++;
                if (enumerable is not ICollection && index >= 200)
                {
                    break;
                }
            }
        }
    }

    private void PopulateDictionaryEntries()
    {
        var canMutate = !IsReadOnlyCollection;

        if (Target is IResourceDictionary resourceDict)
        {
            foreach (var kvp in resourceDict)
            {
                AddDictionaryRow(kvp.Key, kvp.Value, canMutate);
            }

            return;
        }

        if (Target is IDictionary dictionary)
        {
            foreach (DictionaryEntry de in dictionary)
            {
                AddDictionaryRow(de.Key, de.Value, canMutate);
            }

            return;
        }

        if (PropertyPathResolver.TryEnumerateGenericDictionary(Target, out var pairs))
        {
            foreach (var (key, value) in pairs)
            {
                if (key is not null)
                {
                    AddDictionaryRow(key, value, canMutate: false, hasSnapshotValue: true, snapshotValue: value);
                }
            }
        }
    }

    private void AddDictionaryRow(object key, object? value, bool canMutate, bool hasSnapshotValue = false, object? snapshotValue = null)
    {
        var keyText = key.ToString() ?? key.GetType().Name;
        var valueType = value?.GetType() ?? ElementType;
        var entry = new PropertyEntry(
            Target,
            new PropertyEntryKey(PropertyEntryKind.DictionaryEntry, keyText),
            PropertyEntryKind.DictionaryEntry,
            keyText,
            "Entries",
            valueType,
            isReadOnly: !canMutate,
            isNonPublic: false,
            isAttached: false,
            BuildEntryPath,
            _explorer.MutationRecorder,
            RequestOpenEntry,
            _explorer.TogglePin,
            removeRequested: canMutate ? RemoveDictionaryEntry : null,
            copyTextRequested: CopyToClipboard,
            dictionaryKey: key,
            rootTarget: _explorer.RootTarget,
            hasSnapshotValue: hasSnapshotValue,
            snapshotValue: snapshotValue);
        _allEntries.Add(entry);
    }

    private void PopulateImplementedInterfaces()
    {
        var interfaces = Target.GetType()
            .GetInterfaces()
            .OrderBy(i => i.Name, StringComparer.Ordinal)
            .ToList();

        foreach (var iface in interfaces)
        {
            var entry = new PropertyEntry(
                Target,
                new PropertyEntryKey(PropertyEntryKind.InterfaceInfo, iface.FullName ?? iface.Name),
                PropertyEntryKind.InterfaceInfo,
                PropertyEntry.FormatTypeName(iface),
                "Implemented Interfaces",
                iface,
                isReadOnly: true,
                isNonPublic: false,
                isAttached: false,
                BuildEntryPath,
                _explorer.MutationRecorder,
                RequestOpenEntry,
                _explorer.TogglePin,
                copyTextRequested: CopyToClipboard,
                staticInterfaceName: iface.Namespace ?? string.Empty);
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

        RaisePropertyChanged(nameof(ShowUnsetProperties));
        RaisePropertyChanged(nameof(ShowReadOnlyProperties));
        RaisePropertyChanged(nameof(ShowAttachedProperties));
        RaisePropertyChanged(nameof(ShowClrMembers));
        RaisePropertyChanged(nameof(ShowNonPublicMembers));
        RaisePropertyChanged(nameof(ShowOnlyModified));
        RaisePropertyChanged(nameof(UnsetIconKind));
        RaisePropertyChanged(nameof(HasCustomFilterOptions));
        ResetFilterOptionsCommand.RaiseCanExecuteChanged();
        RebuildVisibleEntries();
    }

    private void RebuildVisibleEntries(PropertyEntryKey? preserveKey = null)
    {
        var keyToPreserve = preserveKey ?? _selectedEntry?.Key;

        var pinned = new List<PropertyEntry>();
        var itemsOrEntries = new List<PropertyEntry>();
        var avalonia = new List<PropertyEntry>();
        var attached = new List<PropertyEntry>();
        var clr = new List<PropertyEntry>();
        var nonPublic = new List<PropertyEntry>();
        var interfaces = new List<PropertyEntry>();

        foreach (var entry in _allEntries)
        {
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

            if (Filter.HasActiveFilter && !Filter.Matches(entry.SearchText))
            {
                continue;
            }

            if (entry.IsPinned)
            {
                pinned.Add(entry);
            }
            else if (entry.Kind is PropertyEntryKind.CollectionItem or PropertyEntryKind.DictionaryEntry)
            {
                itemsOrEntries.Add(entry);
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

        VisibleEntries.Clear();
        AppendGroup(pinned, "Pinned");
        AppendGroup(itemsOrEntries, PaneKind == PropertyPaneKind.Dictionary ? "Entries" : "Items");
        AppendGroup(avalonia, PaneKind == PropertyPaneKind.Object ? "Avalonia Properties" : "Collection Properties");
        AppendGroup(attached, "Attached Properties");
        AppendGroup(clr, PaneKind == PropertyPaneKind.Object ? "CLR Properties" : "Properties");
        AppendGroup(nonPublic, "Non-Public Members");
        AppendGroup(interfaces, "Implemented Interfaces");

        RaisePropertyChanged(nameof(VisibleCount));
        RaisePropertyChanged(nameof(TotalCount));
        RaisePropertyChanged(nameof(CountText));
        RaisePropertyChanged(nameof(UnsetIconKind));

        // Restore visual highlight ONLY — SelectedEntry setter has zero navigation side effects.
        if (keyToPreserve is { } key)
        {
            SelectedEntry = VisibleEntries.FirstOrDefault(e => e.Key == key);
        }
        else
        {
            SelectedEntry = null;
        }
    }

    private void AppendGroup(List<PropertyEntry> entries, string header)
    {
        var isFirstVisibleGroup = VisibleEntries.Count == 0;
        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            entry.IsFirstInGroup = i == 0;
            entry.IsFirstVisibleGroup = i == 0 && isFirstVisibleGroup;
            entry.IsAlternateRow = (i & 1) == 1;
            entry.GroupHeaderText = header;
            VisibleEntries.Add(entry);
        }
    }

    private void OnMutationEntriesChanged(object? sender, EventArgs e)
    {
        if (_isDisposed)
        {
            return;
        }

        var needsRebuild = false;
        foreach (var entry in _allEntries)
        {
            var wasModified = entry.IsSessionModified;
            var wasUnset = entry.IsUnset;
            entry.SyncSessionModifiedState();
            if (wasModified || entry.IsSessionModified)
            {
                entry.RefreshValue();
            }

            if ((_showOnlyModified && wasModified != entry.IsSessionModified) ||
                (!_showUnsetProperties && wasUnset != entry.IsUnset))
            {
                needsRebuild = true;
            }
        }

        if (needsRebuild)
        {
            RebuildVisibleEntries();
        }
    }

    private void OnFilterChanged(object? sender, EventArgs e)
    {
        RebuildVisibleEntries();
    }

    private void AddCollectionItem()
    {
        if (!CanAddCollectionItem || Target is not IList list)
        {
            return;
        }

        try
        {
            object? newItem;
            if (!string.IsNullOrWhiteSpace(_newItemText))
            {
                var targetType = _selectedAddType?.Type ?? ElementType;
                if (!TypeInstantiationCatalog.TryCreateFromText(targetType, _newItemText, out newItem, out var parseError))
                {
                    MutationError = parseError;
                    return;
                }
            }
            else if (_selectedAddType is { } option)
            {
                newItem = option.Factory();
            }
            else
            {
                newItem = null;
            }

            list.Add(newItem);
            MutationError = null;
            NewItemText = string.Empty;

            _explorer.MutationRecorder.RecordMutation(
                new PropertyMutationRecord(
                    Target,
                    PropertyPathResolver.FormatPath(PathFromRoot),
                    $"Add[{list.Count - 1}]",
                    null,
                    null,
                    newItem,
                    DateTimeOffset.Now,
                    RootTarget: _explorer.RootTarget,
                    EntryKind: PropertyEntryKind.CollectionItem,
                    MutationKind: PropertyMutationKind.CollectionAdd));

            RebuildAllEntries();
        }
        catch (Exception ex)
        {
            MutationError = (ex.InnerException ?? ex).Message;
        }
    }

    private void RemoveCollectionItem(PropertyEntry entry)
    {
        if (!CanAddCollectionItem || Target is not IList list || entry.CollectionIndex is not { } index)
        {
            return;
        }

        if (index < 0 || index >= list.Count)
        {
            return;
        }

        try
        {
            var oldValue = list[index];
            list.RemoveAt(index);
            MutationError = null;

            _explorer.MutationRecorder.RecordMutation(
                new PropertyMutationRecord(
                    Target,
                    entry.GetCanonicalPath(),
                    $"Remove[{index}]",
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
    }

    private void MoveCollectionItem(PropertyEntry entry, int delta)
    {
        if (!CanAddCollectionItem || Target is not IList list || entry.CollectionIndex is not { } index)
        {
            return;
        }

        var nextIndex = index + delta;
        if (nextIndex < 0 || nextIndex >= list.Count)
        {
            return;
        }

        try
        {
            var item = list[index];
            list.RemoveAt(index);
            list.Insert(nextIndex, item);
            MutationError = null;

            _explorer.MutationRecorder.RecordMutation(
                new PropertyMutationRecord(
                    Target,
                    entry.GetCanonicalPath(),
                    $"Move[{index}->{nextIndex}]",
                    null,
                    index,
                    nextIndex,
                    DateTimeOffset.Now,
                    RootTarget: _explorer.RootTarget,
                    EntryKind: PropertyEntryKind.CollectionItem,
                    MutationKind: PropertyMutationKind.CollectionMove));

            RebuildAllEntries(new PropertyEntryKey(PropertyEntryKind.CollectionItem, $"[{nextIndex}]"));
        }
        catch (Exception ex)
        {
            MutationError = (ex.InnerException ?? ex).Message;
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

    private void AddDictionaryEntry()
    {
        if (!CanAddDictionaryEntry)
        {
            return;
        }

        var key = _newDictionaryKeyText.Trim();
        if (string.IsNullOrEmpty(key))
        {
            MutationError = "Dictionary key cannot be empty.";
            return;
        }

        try
        {
            object? value;
            if (!string.IsNullOrWhiteSpace(_newItemText))
            {
                var targetType = _selectedAddType?.Type ?? ElementType;
                if (!TypeInstantiationCatalog.TryCreateFromText(targetType, _newItemText, out value, out var parseError))
                {
                    MutationError = parseError;
                    return;
                }
            }
            else if (_selectedAddType is { } option)
            {
                value = option.Factory();
            }
            else
            {
                value = null;
            }

            if (Target is IResourceDictionary resourceDict)
            {
                resourceDict[key] = value;
            }
            else if (Target is IDictionary dict)
            {
                dict[key] = value;
            }
            else
            {
                MutationError = "Dictionary is read-only.";
                return;
            }

            MutationError = null;
            NewDictionaryKeyText = string.Empty;
            NewItemText = string.Empty;

            _explorer.MutationRecorder.RecordMutation(
                new PropertyMutationRecord(
                    Target,
                    $"{PropertyPathResolver.FormatPath(PathFromRoot)}{PropertyPathResolver.FormatDictionaryKeyToken(key)}",
                    key,
                    null,
                    null,
                    value,
                    DateTimeOffset.Now,
                    RootTarget: _explorer.RootTarget,
                    EntryKind: PropertyEntryKind.DictionaryEntry,
                    MutationKind: PropertyMutationKind.DictionaryAdd));

            RebuildAllEntries(new PropertyEntryKey(PropertyEntryKind.DictionaryEntry, key));
        }
        catch (Exception ex)
        {
            MutationError = (ex.InnerException ?? ex).Message;
        }
    }

    private void RemoveDictionaryEntry(PropertyEntry entry)
    {
        if (!CanAddDictionaryEntry || entry.DictionaryKey is not { } key)
        {
            return;
        }

        try
        {
            var oldValue = entry.Value;
            if (Target is IResourceDictionary resourceDict)
            {
                resourceDict.Remove(key);
            }
            else if (Target is IDictionary dict)
            {
                dict.Remove(key);
            }
            else
            {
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
                    MutationKind: PropertyMutationKind.DictionaryRemove));

            RebuildAllEntries();
        }
        catch (Exception ex)
        {
            MutationError = (ex.InnerException ?? ex).Message;
        }
    }

    private void CopyToClipboard(string text)
    {
        if (_explorer.ClipboardProvider?.Invoke() is { } clipboard && !string.IsNullOrEmpty(text))
        {
            clipboard.SetTextAsync(text).Detach("Failed to copy property value to clipboard.");
        }
    }

    private static PropertyPaneKind DetectPaneKind(object target, out bool isReadOnly, out Type elementType)
    {
        isReadOnly = true;
        elementType = typeof(object);

        if (target is IResourceDictionary resourceDict)
        {
            isReadOnly = resourceDict.IsReadOnly;
            elementType = typeof(object);
            return PropertyPaneKind.Dictionary;
        }

        if (target is IDictionary dictionary)
        {
            isReadOnly = dictionary.IsReadOnly || dictionary.IsFixedSize;
            var dictInterface = target.GetType().GetInterfaces()
                .FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IDictionary<,>));
            elementType = dictInterface?.GetGenericArguments()[1] ?? typeof(object);
            return PropertyPaneKind.Dictionary;
        }

        var genericDictInterface = target.GetType().GetInterfaces()
            .FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IDictionary<,>));
        if (genericDictInterface is not null)
        {
            isReadOnly = true;
            elementType = genericDictInterface.GetGenericArguments()[1];
            return PropertyPaneKind.Dictionary;
        }

        if (target is IList list)
        {
            isReadOnly = list.IsReadOnly || list.IsFixedSize;
            var listInterface = target.GetType().GetInterfaces()
                .FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IList<>));
            elementType = listInterface?.GetGenericArguments()[0] ??
                (target.GetType().IsArray ? target.GetType().GetElementType() ?? typeof(object) : typeof(object));
            return PropertyPaneKind.Collection;
        }

        if (target is IEnumerable and not string)
        {
            isReadOnly = true;
            var enumInterface = target.GetType().GetInterfaces()
                .FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>));
            elementType = enumInterface?.GetGenericArguments()[0] ?? typeof(object);
            return PropertyPaneKind.Collection;
        }

        return PropertyPaneKind.Object;
    }
}
