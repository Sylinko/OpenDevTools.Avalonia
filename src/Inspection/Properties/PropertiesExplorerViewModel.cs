using System.Collections.ObjectModel;
using Avalonia.Input.Platform;
using OpenDevTools.Avalonia.Services;
using OpenDevTools.Avalonia.Services.AiExport;
using OpenDevTools.Avalonia.Services.SourceMapping;

namespace OpenDevTools.Avalonia.Inspection.Properties;

internal enum PropertiesExplorerMode
{
    DrillIn,
    Columns,
}

internal sealed class PropertiesExplorerViewModel : ObservableObject, IDisposable
{
    public const double DefaultNameColumnWidth = DevToolsColumnDefaults.DefaultPropertyNameWidth;
    public const double MinNameColumnWidth = DevToolsColumnDefaults.MinPropertyNameWidth;
    public const double MaxNameColumnWidth = DevToolsColumnDefaults.MaxPropertyNameWidth;
    public const double DefaultValueColumnWidth = DevToolsColumnDefaults.DefaultPropertyValueWidth;
    public const double MinValueColumnWidth = DevToolsColumnDefaults.MinPropertyValueWidth;
    public const double MaxValueColumnWidth = DevToolsColumnDefaults.MaxPropertyValueWidth;

    internal const int MaxHistoryDepth = 50;

    private readonly List<NavigationHistoryEntry> _backStack = [];
    private readonly List<NavigationHistoryEntry> _forwardStack = [];
    private readonly HashSet<PropertyEntryKey> _pinnedKeys;
    private readonly Func<bool> _showImplementedInterfacesProvider;
    private readonly Action<object, AvaloniaProperty?>? _navigateToElement;
    private readonly Action<object, object>? _revealResource;

    private PropertiesExplorerMode _mode;
    private bool _isEditingAddress;
    private string? _addressError;
    private bool _isDisposed;

    public PropertiesExplorerViewModel(
        object rootTarget,
        string rootLabel,
        PropertyEditorRegistry editorRegistry,
        IPropertyMutationRecorder mutationRecorder,
        HashSet<PropertyEntryKey> pinnedKeys,
        Func<bool> showImplementedInterfacesProvider,
        PropertiesExplorerMode initialMode = PropertiesExplorerMode.DrillIn,
        Func<IClipboard?>? clipboardProvider = null,
        double initialNameColumnWidth = DefaultNameColumnWidth,
        double initialValueColumnWidth = DefaultValueColumnWidth,
        PropertyPaneFilterState? initialRootFilterState = null,
        LiveRefreshHoldService? refreshHold = null,
        ISourceLocator? sourceLocator = null,
        ISourceNavigationService? sourceNavigator = null,
        SourceSnippetReader? snippetReader = null,
        Action<object, AvaloniaProperty?>? navigateToElement = null,
        Action<object, object>? revealResource = null,
        AiExportService? aiExportService = null)
    {
        RootTarget = rootTarget ?? throw new ArgumentNullException(nameof(rootTarget));
        RootLabel = string.IsNullOrWhiteSpace(rootLabel) ? rootTarget.GetType().Name : rootLabel;
        EditorRegistry = editorRegistry ?? throw new ArgumentNullException(nameof(editorRegistry));
        MutationRecorder = mutationRecorder ?? throw new ArgumentNullException(nameof(mutationRecorder));
        _pinnedKeys = pinnedKeys ?? throw new ArgumentNullException(nameof(pinnedKeys));
        _showImplementedInterfacesProvider = showImplementedInterfacesProvider;
        _navigateToElement = navigateToElement;
        _revealResource = revealResource;
        AiExportService = aiExportService;
        _mode = initialMode;
        ClipboardProvider = clipboardProvider;
        RefreshHold = refreshHold;
        SourceLocator = sourceLocator;
        SourceNavigator = sourceNavigator;
        SnippetReader = snippetReader;
        NameColumnWidth = initialNameColumnWidth;
        ValueColumnWidth = initialValueColumnWidth;

        SetModeCommand = new RelayCommand<PropertiesExplorerMode>(m => Mode = m);
        GoBackCommand = new RelayCommand(NavigateBack, () => CanGoBack);
        GoForwardCommand = new RelayCommand(NavigateForward, () => CanGoForward);
        GoUpCommand = new RelayCommand(NavigateUp, () => CanGoUp);
        BeginEditAddressCommand = new RelayCommand(BeginEditAddress);
        CommitAddressCommand = new RelayCommand(CommitAddressEdit);
        CancelAddressEditCommand = new RelayCommand(CancelAddressEdit);

        var rootSegment = new PropertyPathSegment(PropertyPathSegmentKind.Root, RootLabel, RootLabel);
        var rootPane = new PropertyPaneViewModel(
            this,
            RootTarget,
            rootSegment,
            [rootSegment],
            isCloseable: false,
            initialRootFilterState);
        NavigationFrames.Add(rootPane);
        SyncNavigationDerivedState();
    }

    public object RootTarget { get; }

    public string RootLabel { get; }

    public PropertyEditorRegistry EditorRegistry { get; }

    public IPropertyMutationRecorder MutationRecorder { get; }

    public Func<IClipboard?>? ClipboardProvider { get; }

    public LiveRefreshHoldService? RefreshHold { get; }

    public ISourceLocator? SourceLocator { get; }

    public ISourceNavigationService? SourceNavigator { get; }

    public SourceSnippetReader? SnippetReader { get; }

    public AiExportService? AiExportService { get; }

    public bool CanNavigateToElement => _navigateToElement is not null;

    public bool CanRevealResource => _revealResource is not null;

    public bool ShowImplementedInterfaces => _showImplementedInterfacesProvider();

    public ObservableCollection<PropertyPaneViewModel> NavigationFrames { get; } = [];

    public ObservableCollection<AddressBreadcrumbSegment> Breadcrumbs { get; } = [];

    public PropertyPaneViewModel? CurrentFrame => NavigationFrames.Count > 0 ? NavigationFrames[^1] : null;

    public PropertyPaneFilterState CaptureRootFilterState()
    {
        return NavigationFrames.Count > 0 ? NavigationFrames[0].CaptureFilterState() : PropertyPaneFilterState.Default;
    }

    public PropertiesExplorerMode Mode
    {
        get => _mode;
        set
        {
            if (SetProperty(ref _mode, value))
            {
                RaisePropertyChanged(nameof(IsDrillInMode));
                RaisePropertyChanged(nameof(IsColumnsMode));
                foreach (var frame in NavigationFrames)
                {
                    frame.NotifyExplorerModeChanged();
                }

                ModeChanged?.Invoke(this, value);
            }
        }
    }

    public bool IsDrillInMode => _mode == PropertiesExplorerMode.DrillIn;

    public bool IsColumnsMode => _mode == PropertiesExplorerMode.Columns;

    public double NameColumnWidth
    {
        get;
        set
        {
            var clamped = Math.Clamp(value, MinNameColumnWidth, MaxNameColumnWidth);
            if (Math.Abs(field - clamped) < 0.01)
            {
                return;
            }

            field = clamped;
            RaisePropertyChanged();
            foreach (var frame in NavigationFrames)
            {
                frame.NotifyNameColumnWidthChanged();
            }

            NameColumnWidthChanged?.Invoke(this, clamped);
        }
    }

    public double ValueColumnWidth
    {
        get;
        set
        {
            var clamped = Math.Clamp(value, MinValueColumnWidth, MaxValueColumnWidth);
            if (Math.Abs(field - clamped) < 0.01)
            {
                return;
            }

            field = clamped;
            RaisePropertyChanged();
            foreach (var frame in NavigationFrames)
            {
                frame.NotifyValueColumnWidthChanged();
            }

            ValueColumnWidthChanged?.Invoke(this, clamped);
        }
    }

    public string AddressText { get; private set; } = string.Empty;

    public bool IsEditingAddress
    {
        get => _isEditingAddress;
        set => SetProperty(ref _isEditingAddress, value);
    }

    public string EditableAddressText
    {
        get;
        set => SetProperty(ref field, value);
    } = string.Empty;

    public string? AddressError
    {
        get => _addressError;
        private set
        {
            if (SetProperty(ref _addressError, value))
            {
                RaisePropertyChanged(nameof(HasAddressError));
            }
        }
    }

    public bool HasAddressError => !string.IsNullOrEmpty(_addressError);

    public bool CanGoBack => _backStack.Count > 0;

    public bool CanGoForward => _forwardStack.Count > 0;

    internal int BackHistoryCount => _backStack.Count;

    internal int ForwardHistoryCount => _forwardStack.Count;

    public bool CanGoUp => NavigationFrames.Count > 1;

    public ICommand SetModeCommand { get; }

    public RelayCommand GoBackCommand { get; }

    public RelayCommand GoForwardCommand { get; }

    public RelayCommand GoUpCommand { get; }

    public ICommand BeginEditAddressCommand { get; }

    public ICommand CommitAddressCommand { get; }

    public ICommand CancelAddressEditCommand { get; }

    public event EventHandler<PropertiesExplorerMode>? ModeChanged;

    public event EventHandler<double>? NameColumnWidthChanged;

    public event EventHandler<double>? ValueColumnWidthChanged;

    public bool IsPinned(PropertyEntryKey key)
    {
        return _pinnedKeys.Contains(key);
    }

    public void TogglePin(PropertyEntry entry)
    {
        if (!_pinnedKeys.Add(entry.Key))
        {
            _pinnedKeys.Remove(entry.Key);
        }

        foreach (var frame in NavigationFrames)
        {
            frame.RefreshPinnedStatesAndGroup();
        }
    }

    public void OpenEntry(PropertyPaneViewModel sourcePane, PropertyEntry entry)
    {
        if (_isDisposed || !entry.CanDrillIn || entry.Value is not { } targetValue)
        {
            return;
        }

        var sourceIndex = NavigationFrames.IndexOf(sourcePane);
        if (sourceIndex < 0)
        {
            return;
        }

        PushBackSnapshot();
        _forwardStack.Clear();

        TrimFramesAfter(sourceIndex);

        var nextSegment = entry.ToPathSegment();
        var nextPath = new List<PropertyPathSegment>(sourcePane.PathFromRoot.Count + 1);
        nextPath.AddRange(sourcePane.PathFromRoot);
        nextPath.Add(nextSegment);

        var nextPane = new PropertyPaneViewModel(
            this,
            targetValue,
            nextSegment,
            nextPath,
            isCloseable: true,
            sourcePane.CaptureFilterState().ForChildPane());

        NavigationFrames.Add(nextPane);
        AddressError = null;
        IsEditingAddress = false;
        SyncNavigationDerivedState();
    }

    public void OpenAuxiliaryTarget(PropertyPaneViewModel sourcePane, object? target, string displayLabel)
    {
        if (_isDisposed || target is null)
        {
            return;
        }

        var sourceIndex = NavigationFrames.IndexOf(sourcePane);
        if (sourceIndex < 0)
        {
            return;
        }

        PushBackSnapshot();
        _forwardStack.Clear();

        TrimFramesAfter(sourceIndex);

        var nextSegment = new PropertyPathSegment(PropertyPathSegmentKind.Auxiliary, displayLabel, displayLabel);
        var nextPath = new List<PropertyPathSegment>(sourcePane.PathFromRoot.Count + 1);
        nextPath.AddRange(sourcePane.PathFromRoot);
        nextPath.Add(nextSegment);

        var nextPane = new PropertyPaneViewModel(
            this,
            target,
            nextSegment,
            nextPath,
            isCloseable: true,
            sourcePane.CaptureFilterState().ForChildPane());

        NavigationFrames.Add(nextPane);
        AddressError = null;
        IsEditingAddress = false;
        SyncNavigationDerivedState();
    }

    public void NavigateToFrame(int frameIndex)
    {
        if (_isDisposed || frameIndex < 0 || frameIndex >= NavigationFrames.Count - 1)
        {
            return;
        }

        PushBackSnapshot();
        _forwardStack.Clear();

        TrimFramesAfter(frameIndex);
        AddressError = null;
        IsEditingAddress = false;
        SyncNavigationDerivedState();
    }

    public void CloseFrame(PropertyPaneViewModel pane)
    {
        var index = NavigationFrames.IndexOf(pane);
        if (index <= 0)
        {
            return;
        }

        NavigateToFrame(index - 1);
    }

    public void NavigateUp()
    {
        if (NavigationFrames.Count <= 1)
        {
            return;
        }

        NavigateToFrame(NavigationFrames.Count - 2);
    }

    public void NavigateBack()
    {
        if (_backStack.Count == 0)
        {
            return;
        }

        var currentEntry = CaptureCurrentHistoryEntry();
        var targetEntry = PopHistory(_backStack);
        if (TryRestoreHistoryEntry(targetEntry, out var backError))
        {
            if (currentEntry is not null)
            {
                PushHistory(_forwardStack, currentEntry);
            }

            AddressError = null;
            IsEditingAddress = false;
        }
        else
        {
            AddressError = backError;
        }

        SyncNavigationDerivedState();
    }

    public void NavigateForward()
    {
        if (_forwardStack.Count == 0)
        {
            return;
        }

        var currentEntry = CaptureCurrentHistoryEntry();
        var targetEntry = PopHistory(_forwardStack);
        if (TryRestoreHistoryEntry(targetEntry, out var forwardError))
        {
            if (currentEntry is not null)
            {
                PushHistory(_backStack, currentEntry);
            }

            AddressError = null;
            IsEditingAddress = false;
        }
        else
        {
            AddressError = forwardError;
        }

        SyncNavigationDerivedState();
    }

    public bool NavigateByPath(string pathText)
    {
        if (_isDisposed)
        {
            return false;
        }

        var previousEntry = CaptureCurrentHistoryEntry();
        var previousPath = AddressText;
        if (!TryApplyPath(pathText, out var error))
        {
            AddressError = error;
            return false;
        }

        if (!string.Equals(previousPath, AddressText, StringComparison.Ordinal) && previousEntry is not null)
        {
            PushHistory(_backStack, previousEntry);
            _forwardStack.Clear();
        }

        AddressError = null;
        IsEditingAddress = false;
        SyncNavigationDerivedState();
        return true;
    }

    public void NavigateToProperty(AvaloniaProperty property)
    {
        if (_isDisposed || NavigationFrames.Count == 0)
        {
            return;
        }

        if (NavigationFrames.Count > 1)
        {
            NavigateToFrame(0);
        }
        else
        {
            AddressError = null;
            IsEditingAddress = false;
        }

        NavigationFrames[0].FocusAvaloniaProperty(property);
    }

    public void NavigateToElement(object target, AvaloniaProperty? property = null)
    {
        if (_isDisposed || _navigateToElement is null)
        {
            return;
        }

        _navigateToElement(target, property);
    }

    public void RevealResource(object target, object resourceKey)
    {
        if (_isDisposed || _revealResource is null)
        {
            return;
        }

        _revealResource(target, resourceKey);
    }

    public void BeginEditAddress()
    {
        EditableAddressText = GetEditableAddressText();
        AddressError = null;
        IsEditingAddress = true;
    }

    private string GetEditableAddressText()
    {
        if (CurrentFrame is not { } frame)
        {
            return RootLabel;
        }

        var path = frame.PathFromRoot;
        var auxIndex = -1;
        for (var i = 0; i < path.Count; i++)
        {
            if (path[i].Kind == PropertyPathSegmentKind.Auxiliary)
            {
                auxIndex = i;
                break;
            }
        }

        if (auxIndex < 0)
        {
            return AddressText;
        }

        return auxIndex == 0
            ? RootLabel
            : PropertyPathResolver.FormatPath(path.Take(auxIndex).ToList());
    }

    public void CommitAddressEdit()
    {
        if (NavigateByPath(EditableAddressText))
        {
            IsEditingAddress = false;
        }
    }

    public void CancelAddressEdit()
    {
        IsEditingAddress = false;
        AddressError = null;
        EditableAddressText = AddressText;
    }

    public void RefreshImplementedInterfacesVisibility()
    {
        foreach (var frame in NavigationFrames)
        {
            frame.RebuildForOptionsChange();
        }
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        foreach (var frame in NavigationFrames)
        {
            frame.Dispose();
        }

        NavigationFrames.Clear();
        Breadcrumbs.Clear();
        _backStack.Clear();
        _forwardStack.Clear();
    }

    private void PushBackSnapshot()
    {
        if (CaptureCurrentHistoryEntry() is { } entry)
        {
            PushHistory(_backStack, entry);
        }
    }

    private static void PushHistory(List<NavigationHistoryEntry> stack, NavigationHistoryEntry entry)
    {
        stack.Add(entry);
        if (stack.Count > MaxHistoryDepth)
        {
            stack.RemoveAt(0);
        }
    }

    private static NavigationHistoryEntry PopHistory(List<NavigationHistoryEntry> stack)
    {
        var lastIndex = stack.Count - 1;
        var entry = stack[lastIndex];
        stack.RemoveAt(lastIndex);
        return entry;
    }

    private NavigationHistoryEntry? CaptureCurrentHistoryEntry()
    {
        if (NavigationFrames.Count == 0)
        {
            return null;
        }

        var frames = new List<NavigationHistoryFrame>(NavigationFrames.Count);
        foreach (var frame in NavigationFrames)
        {
            frames.Add(new NavigationHistoryFrame(frame.Segment, frame.Target, frame.CaptureFilterState()));
        }

        return new NavigationHistoryEntry(AddressText, frames);
    }

    private bool TryRestoreHistoryEntry(NavigationHistoryEntry entry, out string? error)
    {
        var hasAuxiliary = entry.Frames.Any(static f => f.Segment.Kind == PropertyPathSegmentKind.Auxiliary);
        if (!hasAuxiliary && !string.IsNullOrEmpty(entry.AddressPath) && TryApplyPath(entry.AddressPath, out error))
        {
            return true;
        }

        if (entry.Frames.Count == 0)
        {
            error = "History entry is empty.";
            return false;
        }

        var sharedCount = 0;
        var maxShared = Math.Min(NavigationFrames.Count, entry.Frames.Count);
        while (sharedCount < maxShared &&
               ReferenceEquals(NavigationFrames[sharedCount].Target, entry.Frames[sharedCount].Target) &&
               NavigationFrames[sharedCount].Segment == entry.Frames[sharedCount].Segment)
        {
            sharedCount++;
        }

        TrimFramesAfter(Math.Max(0, sharedCount - 1));

        var pathSoFar = new List<PropertyPathSegment>(entry.Frames.Count);
        for (var i = 0; i < sharedCount; i++)
        {
            pathSoFar.Add(entry.Frames[i].Segment);
        }

        for (var i = sharedCount; i < entry.Frames.Count; i++)
        {
            var frame = entry.Frames[i];
            pathSoFar.Add(frame.Segment);
            var pane = new PropertyPaneViewModel(
                this,
                frame.Target,
                frame.Segment,
                pathSoFar.ToList(),
                isCloseable: i > 0,
                frame.FilterState);
            NavigationFrames.Add(pane);
        }

        UpdateAddressTextOnly();
        error = null;
        return true;
    }

    private bool TryApplyPath(string pathText, out string? error)
    {
        if (!PropertyPathResolver.TryResolve(RootTarget, RootLabel, pathText, out var chain, out error))
        {
            return false;
        }

        // Preserve existing panes where target matches along the prefix to avoid unnecessary teardown.
        var sharedCount = 0;
        var maxShared = Math.Min(NavigationFrames.Count, chain.Count);
        while (sharedCount < maxShared &&
               ReferenceEquals(NavigationFrames[sharedCount].Target, chain[sharedCount].Target) &&
               NavigationFrames[sharedCount].Segment == chain[sharedCount].Segment)
        {
            sharedCount++;
        }

        TrimFramesAfter(Math.Max(0, sharedCount - 1));

        var pathSoFar = new List<PropertyPathSegment>(chain.Count);
        for (var i = 0; i < sharedCount; i++)
        {
            pathSoFar.Add(chain[i].Segment);
        }

        for (var i = sharedCount; i < chain.Count; i++)
        {
            var (segment, target) = chain[i];
            pathSoFar.Add(segment);
            var parentFilter = i > 0 ? NavigationFrames[i - 1].CaptureFilterState().ForChildPane() : null;
            var pane = new PropertyPaneViewModel(
                this,
                target,
                segment,
                pathSoFar.ToList(),
                isCloseable: i > 0,
                parentFilter);
            NavigationFrames.Add(pane);
        }

        UpdateAddressTextOnly();
        return true;
    }

    private void TrimFramesAfter(int lastIndexToKeep)
    {
        while (NavigationFrames.Count > lastIndexToKeep + 1)
        {
            var last = NavigationFrames[^1];
            NavigationFrames.RemoveAt(NavigationFrames.Count - 1);
            last.Dispose();
        }
    }

    private void UpdateAddressTextOnly()
    {
        AddressText = CurrentFrame is { } frame
            ? PropertyPathResolver.FormatPath(frame.PathFromRoot)
            : RootLabel;
    }

    private void SyncNavigationDerivedState()
    {
        UpdateAddressTextOnly();
        if (!_isEditingAddress)
        {
            EditableAddressText = AddressText;
        }

        RaisePropertyChanged(nameof(CurrentFrame));
        RaisePropertyChanged(nameof(AddressText));
        RaisePropertyChanged(nameof(CanGoBack));
        RaisePropertyChanged(nameof(CanGoForward));
        RaisePropertyChanged(nameof(CanGoUp));

        GoBackCommand.RaiseCanExecuteChanged();
        GoForwardCommand.RaiseCanExecuteChanged();
        GoUpCommand.RaiseCanExecuteChanged();

        Breadcrumbs.Clear();
        for (var i = 0; i < NavigationFrames.Count; i++)
        {
            var frame = NavigationFrames[i];
            var frameIndex = i;
            var isAuxiliary = frame.Segment.Kind == PropertyPathSegmentKind.Auxiliary;
            var separatorText = isAuxiliary ? "\u2192" : "\u203A";
            Breadcrumbs.Add(new AddressBreadcrumbSegment(
                frame.Title,
                i > 0,
                separatorText,
                i == NavigationFrames.Count - 1,
                isAuxiliary,
                new RelayCommand(() => NavigateToFrame(frameIndex))));

            // Highlight which row in pane i leads into pane i + 1 (purely visual cue; skip auxiliary jumps).
            var nextToken = i + 1 < NavigationFrames.Count &&
                            NavigationFrames[i + 1].Segment.Kind != PropertyPathSegmentKind.Auxiliary
                ? NavigationFrames[i + 1].Segment.PathToken
                : null;
            frame.UpdateActiveDrillInHighlight(nextToken);
        }
    }

    internal sealed record AddressBreadcrumbSegment(
        string Label,
        bool ShowSeparator,
        string SeparatorText,
        bool IsCurrent,
        bool IsAuxiliary,
        ICommand SelectCommand);

    private sealed record NavigationHistoryFrame(
        PropertyPathSegment Segment,
        object Target,
        PropertyPaneFilterState FilterState);

    private sealed record NavigationHistoryEntry(
        string AddressPath,
        IReadOnlyList<NavigationHistoryFrame> Frames);
}
