using System.Collections.ObjectModel;
using Avalonia.Input.Platform;
using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Services;
using OpenDevTools.Avalonia.Services.AiExport;
using OpenDevTools.Avalonia.Services.Console;

namespace OpenDevTools.Avalonia.Views.Console;

internal sealed class ConsoleSourceToggleItem(ConsoleSourceDescriptor descriptor, Action<string, bool> setEnabledAction) : ObservableObject
{
    private bool _isEnabled = descriptor.IsEnabled;

    public string Name { get; } = descriptor.Name;

    public string DisplayName { get; } = descriptor.DisplayName;

    public string? Description { get; } = descriptor.Description;

    public bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            if (SetProperty(ref _isEnabled, value))
            {
                setEnabledAction(Name, value);
            }
        }
    }

    public void SyncFrom(ConsoleSourceDescriptor descriptor)
    {
        SetProperty(ref _isEnabled, descriptor.IsEnabled, nameof(IsEnabled));
    }
}

internal sealed class ConsoleFilterChipItem(ConsoleFilterChip chip, Action<ConsoleFilterChip> removeAction)
{
    public ConsoleFilterChip Chip { get; } = chip;

    public string DisplayText => Chip.DisplayText;

    public bool IsExclude => Chip.IsExclude;

    public ICommand RemoveCommand { get; } = new RelayCommand(() => removeAction(chip));
}

internal sealed class ConsoleViewModel : ActivatableViewModel
{
    private const int MaxIncrementalEvictionRuns = 256;

    private static readonly TimeSpan RefreshThrottleInterval = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan FilterDebounceDelay = TimeSpan.FromMilliseconds(120);

    private readonly DevToolsSession _session;
    private readonly Func<IClipboard?> _clipboardProvider;
    private readonly Action<object> _locateElementAction;
    private readonly LiveRefreshScheduler _refreshScheduler;
    private readonly DebounceExecutor<DispatcherDebounceTimer> _filterDebouncer;
    private readonly ConsoleSnapshotScratch _snapshotScratch = new();
    private readonly List<DevToolsLogRecord> _scratchRecords = [];
    private readonly List<ConsoleLogRowViewModel> _scratchRows = [];
    private readonly List<(int StartIndex, int Count)> _evictionRuns = [];
    private readonly Queue<long>[] _filteredLevelQueues = [new(), new(), new(), new(), new(), new()];
    private readonly long[] _lastMaxEvictedByLevel = new long[ConsoleLogCollectorService.LevelCount];
    private readonly HashSet<long> _expandedSequenceIds = [];
    private readonly List<ConsoleLogRowViewModel> _findMatchRows = [];
    private readonly int[] _levelCounts = new int[ConsoleLogCollectorService.LevelCount];
    private readonly bool[] _levelEnabled = [true, true, true, true, true, true];

    private ConsoleLogQuery _activeQuery;
    private long _lastAppliedSequenceId;
    private int _pendingDispatchFlag;
    private int _needsFullReset;
    private bool _isAutoScrollEnabled = true;
    private bool _isFindBarOpen;
    private string _findQuery = string.Empty;
    private bool _findCaseSensitive;
    private int _currentFindMatchIndex = -1;
    private int _totalSnapshotCount;
    private ConsoleLogRowViewModel? _selectedRow;

    public ConsoleViewModel(
        DevToolsSession session,
        Func<IClipboard?> clipboardProvider,
        Action<object> locateElementAction)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _clipboardProvider = clipboardProvider ?? throw new ArgumentNullException(nameof(clipboardProvider));
        _locateElementAction = locateElementAction ?? throw new ArgumentNullException(nameof(locateElementAction));

        Filter = new FilterMatcher();
        Filter.FilterChanged += OnFilterChanged;
        LifetimeDisposables.Add(Disposable.Create(() => Filter.FilterChanged -= OnFilterChanged));

        _activeQuery = ConsoleLogQueryParser.Parse(string.Empty, false, false, false, null, Filter);

        _filterDebouncer = new DebounceExecutor<DispatcherDebounceTimer>(ApplyFilterNow, FilterDebounceDelay);
        LifetimeDisposables.Add(_filterDebouncer);

        _refreshScheduler = new LiveRefreshScheduler(
            SyncFromCollector,
            _session.RefreshHold,
            RefreshThrottleInterval,
            priority: DispatcherPriority.Background,
            canRefresh: () => IsViewActive && !IsDisposed,
            leadingEdge: true);
        LifetimeDisposables.Add(_refreshScheduler);

        LifetimeDisposables.Add(CopyFeedback);

        TogglePauseCommand = new RelayCommand(() => _session.LogCollector.IsPaused = !_session.LogCollector.IsPaused);
        ClearCommand = new RelayCommand(() => _session.LogCollector.Clear());
        CollapseAllCommand = new RelayCommand(CollapseAll, () => _expandedSequenceIds.Count > 0);
        ToggleAutoScrollCommand = new RelayCommand(() => IsAutoScrollEnabled = !IsAutoScrollEnabled);
        ExportFilteredJsonlCommand = new RelayCommand(() => ExportFilteredFile(DiagnosticExportFormat.Jsonl, useFilePicker: false), () => Rows.Count > 0);
        ExportFilteredTsvCommand = new RelayCommand(() => ExportFilteredFile(DiagnosticExportFormat.Tsv, useFilePicker: false), () => Rows.Count > 0);
        SaveFilteredLogsAsCommand = new RelayCommand(() => ExportFilteredFile(DiagnosticExportFormat.Jsonl, useFilePicker: true), () => Rows.Count > 0);
        CopyFilteredCommand = new RelayCommand(CopyFiltered, () => Rows.Count > 0);
        CopyErrorsAndWarningsCommand = new RelayCommand(CopyErrorsAndWarnings, () => Rows.Count > 0);
        AiActions =
        [
            new AiCopyMenuAction("Export TSV & Copy Path", DevIconKind.Download, () => ExportFilteredFile(DiagnosticExportFormat.Tsv, useFilePicker: false), () => Rows.Count > 0, Hint: "TSV"),
            new AiCopyMenuAction("Save As...", DevIconKind.FileCode, () => ExportFilteredFile(DiagnosticExportFormat.Jsonl, useFilePicker: true), () => Rows.Count > 0, Hint: "File"),
            new AiCopyMenuAction("Copy Errors & Warnings", DevIconKind.AlertTriangle, CopyErrorsAndWarnings, () => Rows.Count > 0, IsSeparatorBefore: true, Hint: "MD"),
            new AiCopyMenuAction("Copy Filtered Summary", DevIconKind.Copy, CopyFiltered, () => Rows.Count > 0, Hint: "MD"),
        ];
        ResetFiltersCommand = new RelayCommand(ResetFilters);
        ClearChipsCommand = new RelayCommand(ClearChips, () => FilterChips.Count > 0);
        CloseFindCommand = new RelayCommand(() => IsFindBarOpen = false);
        FindNextCommand = new RelayCommand(() => NavigateFindMatch(+1), () => _findMatchRows.Count > 0);
        FindPreviousCommand = new RelayCommand(() => NavigateFindMatch(-1), () => _findMatchRows.Count > 0);

        AvaloniaMinLevelOptions =
        [
            DevToolsLogLevel.Verbose,
            DevToolsLogLevel.Debug,
            DevToolsLogLevel.Information,
            DevToolsLogLevel.Warning,
            DevToolsLogLevel.Error,
            DevToolsLogLevel.Fatal,
        ];

        _session.LogCollector.LogsChanged += OnLogsChanged;
        _session.LogCollector.SourcesChanged += OnSourcesChanged;
        LifetimeDisposables.Add(
            Disposable.Create(() =>
            {
                _session.LogCollector.LogsChanged -= OnLogsChanged;
                _session.LogCollector.SourcesChanged -= OnSourcesChanged;
            }));
        LifetimeDisposables.SubscribePropertyChanged(_session.LogCollector, OnCollectorPropertyChanged);
        LifetimeDisposables.SubscribePropertyChanged(_session.Settings, OnSettingsPropertyChanged);

        SyncSources();
        UpdateTelemetrySummary();
    }

    public event EventHandler<ConsoleLogRowViewModel>? ScrollToRowRequested;

    public FilterMatcher Filter { get; }

    public CopyFeedbackState CopyFeedback { get; } = new("Export", defaultIconKind: DevIconKind.Download);

    public RelayCommand ExportFilteredJsonlCommand { get; }

    public RelayCommand ExportFilteredTsvCommand { get; }

    public RelayCommand SaveFilteredLogsAsCommand { get; }

    public DevToolsSettingsService Settings => _session.Settings;

    public IReadOnlyList<AiCopyMenuAction> AiActions { get; }

    public RelayCommand CopyErrorsAndWarningsCommand { get; }

    public BulkObservableCollection<ConsoleLogRowViewModel> Rows { get; } = [];

    public ObservableCollection<ConsoleFilterChipItem> FilterChips { get; } = [];

    public ObservableCollection<ConsoleSourceToggleItem> SourceItems { get; } = [];

    public IReadOnlyList<DevToolsLogLevel> AvaloniaMinLevelOptions { get; }

    public DevToolsLogLevel AvaloniaLoggerMinLevel
    {
        get => _session.Settings.ConsoleAvaloniaLoggerMinLevel;
        set => _session.Settings.ConsoleAvaloniaLoggerMinLevel = value;
    }

    public bool GroupDuplicates
    {
        get => _session.Settings.ConsoleGroupDuplicates;
        set => _session.Settings.ConsoleGroupDuplicates = value;
    }

    public string CaptureFilter
    {
        get => _session.Settings.ConsoleCaptureFilter;
        set => _session.Settings.ConsoleCaptureFilter = value;
    }

    public bool HasActiveCaptureFilter => !string.IsNullOrWhiteSpace(CaptureFilter);

    public bool IsAvaloniaLoggerEnabled => _session.Settings.ConsoleCaptureAvaloniaLogger;

    public bool IsPaused => _session.LogCollector.IsPaused;

    public bool IsActivelyCapturing => _session.LogCollector.IsActivelyCapturing;

    public string PauseToolTip => IsActivelyCapturing ? "Pause log capture" : "Resume log capture";

    public bool IsAutoScrollEnabled
    {
        get => _isAutoScrollEnabled;
        set
        {
            if (SetProperty(ref _isAutoScrollEnabled, value))
            {
                RaisePropertyChanged(nameof(AutoScrollToolTip));
            }
        }
    }

    public string AutoScrollToolTip => IsAutoScrollEnabled ? "Auto-scroll enabled (scroll up to pause)" : "Auto-scroll paused (click to follow tail)";

    public bool IsEmpty => Rows.Count == 0;

    public string EmptyStateText => _totalSnapshotCount == 0 ?
        "No logs captured yet. Emit Avalonia, Trace, or app logs to inspect them here." :
        "No log entries match the current filters.";

    public bool HasFilterChips => FilterChips.Count > 0;

    public bool HasExpandedRows => _expandedSequenceIds.Count > 0;

    public int ExpandedCount => _expandedSequenceIds.Count;

    public bool HasActiveFilters =>
        Filter.HasActiveFilter ||
        FilterChips.Count > 0 ||
        !_levelEnabled.All(static enabled => enabled);

    public ConsoleLogRowViewModel? SelectedRow
    {
        get => _selectedRow;
        set => SetProperty(ref _selectedRow, value);
    }

    public bool ShowVerbose
    {
        get => _levelEnabled[(int)DevToolsLogLevel.Verbose];
        set => SetLevelEnabled(DevToolsLogLevel.Verbose, value);
    }

    public bool ShowDebug
    {
        get => _levelEnabled[(int)DevToolsLogLevel.Debug];
        set => SetLevelEnabled(DevToolsLogLevel.Debug, value);
    }

    public bool ShowInformation
    {
        get => _levelEnabled[(int)DevToolsLogLevel.Information];
        set => SetLevelEnabled(DevToolsLogLevel.Information, value);
    }

    public bool ShowWarning
    {
        get => _levelEnabled[(int)DevToolsLogLevel.Warning];
        set => SetLevelEnabled(DevToolsLogLevel.Warning, value);
    }

    public bool ShowError
    {
        get => _levelEnabled[(int)DevToolsLogLevel.Error];
        set => SetLevelEnabled(DevToolsLogLevel.Error, value);
    }

    public bool ShowFatal
    {
        get => _levelEnabled[(int)DevToolsLogLevel.Fatal];
        set => SetLevelEnabled(DevToolsLogLevel.Fatal, value);
    }

    public int VerboseCount => _levelCounts[(int)DevToolsLogLevel.Verbose];

    public int DebugCount => _levelCounts[(int)DevToolsLogLevel.Debug];

    public int InformationCount => _levelCounts[(int)DevToolsLogLevel.Information];

    public int WarningCount => _levelCounts[(int)DevToolsLogLevel.Warning];

    public int ErrorCount => _levelCounts[(int)DevToolsLogLevel.Error];

    public int FatalCount => _levelCounts[(int)DevToolsLogLevel.Fatal];

    public string TelemetrySummaryText
    {
        get;
        private set => SetProperty(ref field, value);
    } = "0 logs";

    public bool IsFindBarOpen
    {
        get => _isFindBarOpen;
        set
        {
            if (!SetProperty(ref _isFindBarOpen, value))
            {
                return;
            }

            if (!value)
            {
                ClearFindHighlights();
            }
            else
            {
                RecomputeFindMatches(scrollToFirst: true);
            }
        }
    }

    public string FindQuery
    {
        get => _findQuery;
        set
        {
            if (SetProperty(ref _findQuery, value))
            {
                RecomputeFindMatches(scrollToFirst: true);
            }
        }
    }

    public bool FindCaseSensitive
    {
        get => _findCaseSensitive;
        set
        {
            if (SetProperty(ref _findCaseSensitive, value))
            {
                RecomputeFindMatches(scrollToFirst: true);
            }
        }
    }

    public int FindMatchCount => _findMatchRows.Count;

    public int CurrentFindMatchNumber =>
        _currentFindMatchIndex >= 0 && _currentFindMatchIndex < _findMatchRows.Count ? _currentFindMatchIndex + 1 : 0;

    public string FindMatchSummary => string.IsNullOrEmpty(_findQuery) ?
        string.Empty :
        $"{CurrentFindMatchNumber.ToString(CultureInfo.InvariantCulture)} / {_findMatchRows.Count.ToString(CultureInfo.InvariantCulture)}";

    public RelayCommand TogglePauseCommand { get; }

    public RelayCommand ClearCommand { get; }

    public RelayCommand CollapseAllCommand { get; }

    public RelayCommand ToggleAutoScrollCommand { get; }

    public RelayCommand CopyFilteredCommand { get; }

    public RelayCommand ResetFiltersCommand { get; }

    public RelayCommand ClearChipsCommand { get; }

    public RelayCommand CloseFindCommand { get; }

    public RelayCommand FindNextCommand { get; }

    public RelayCommand FindPreviousCommand { get; }

    public void SoloLevel(DevToolsLogLevel level)
    {
        var targetIndex = (int)level;
        var isAlreadySolo = true;
        for (var i = 0; i < _levelEnabled.Length; i++)
        {
            var expected = i == targetIndex;
            if (_levelEnabled[i] != expected)
            {
                isAlreadySolo = false;
                break;
            }
        }

        for (var i = 0; i < _levelEnabled.Length; i++)
        {
            _levelEnabled[i] = isAlreadySolo || i == targetIndex;
        }

        RaiseAllLevelProperties();
        ApplyFilterNow();
    }

    public void AddFilterChip(ConsoleFilterChip chip)
    {
        for (var i = FilterChips.Count - 1; i >= 0; i--)
        {
            var existing = FilterChips[i].Chip;
            if (existing.Kind == chip.Kind &&
                string.Equals(existing.Key, chip.Key, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(existing.Value, chip.Value, StringComparison.OrdinalIgnoreCase))
            {
                if (existing.IsExclude == chip.IsExclude)
                {
                    return;
                }

                FilterChips.RemoveAt(i);
            }
        }

        FilterChips.Add(new ConsoleFilterChipItem(chip, RemoveFilterChip));
        RaisePropertyChanged(nameof(HasFilterChips));
        ClearChipsCommand.RaiseCanExecuteChanged();
        ApplyFilterNow();
    }

    public void RemoveFilterChip(ConsoleFilterChip chip)
    {
        for (var i = FilterChips.Count - 1; i >= 0; i--)
        {
            if (FilterChips[i].Chip == chip)
            {
                FilterChips.RemoveAt(i);
                RaisePropertyChanged(nameof(HasFilterChips));
                ClearChipsCommand.RaiseCanExecuteChanged();
                ApplyFilterNow();
                return;
            }
        }
    }

    public void ClearChips()
    {
        if (FilterChips.Count == 0)
        {
            return;
        }

        FilterChips.Clear();
        RaisePropertyChanged(nameof(HasFilterChips));
        ClearChipsCommand.RaiseCanExecuteChanged();
        ApplyFilterNow();
    }

    public void CollapseAll()
    {
        if (_expandedSequenceIds.Count == 0)
        {
            return;
        }

        _expandedSequenceIds.Clear();
        foreach (var row in Rows)
        {
            row.CollapseWithoutNotify();
        }

        RaiseExpandedStateChanged();
    }

    public void IgnoreAtSource(string source, string? category = null)
    {
        var pattern = string.IsNullOrWhiteSpace(category) ? source : $"{source}/{category}";
        CaptureFilter = Common.CaptureFilter.AppendExclude(CaptureFilter, pattern);
    }

    public void ResetFilters()
    {
        _filterDebouncer.Cancel();
        for (var i = 0; i < _levelEnabled.Length; i++)
        {
            _levelEnabled[i] = true;
        }

        FilterChips.Clear();
        RaisePropertyChanged(nameof(HasFilterChips));
        ClearChipsCommand.RaiseCanExecuteChanged();
        RaiseAllLevelProperties();

        Filter.ApplyState(FilterMatcherState.Default, notify: false);
        ApplyFilterNow();
    }

    internal void FlushFilterDebounce()
    {
        _filterDebouncer.Cancel();
        ApplyFilterNow();
    }

    internal void SyncNow()
    {
        _refreshScheduler.CancelPending();
        SyncFromCollector();
    }

    protected override void OnActivated(CompositeDisposable activeDisposables)
    {
        base.OnActivated(activeDisposables);
        SyncSources();
        Volatile.Write(ref _needsFullReset, 1);
        SyncFromCollector();
    }

    protected override void OnDeactivated()
    {
        _refreshScheduler.StopTimer();
        base.OnDeactivated();
    }

    protected override void OnDisposing()
    {
        DisposeAllRows();
        _expandedSequenceIds.Clear();
        _findMatchRows.Clear();
        base.OnDisposing();
    }

    private void OnLogsChanged(ConsoleLogChangeKind kind, DevToolsLogRecord? record)
    {
        if (IsDisposed)
        {
            return;
        }

        if (kind is ConsoleLogChangeKind.Cleared or ConsoleLogChangeKind.CapacityChanged)
        {
            Volatile.Write(ref _needsFullReset, 1);
        }

        if (!IsViewActive && kind != ConsoleLogChangeKind.StateChanged)
        {
            return;
        }

        if (Dispatcher.UIThread.CheckAccess())
        {
            _refreshScheduler.Request();
            return;
        }

        if (Interlocked.Exchange(ref _pendingDispatchFlag, 1) == 0)
        {
            Dispatcher.UIThread.Post(OnBackgroundLogBatch, DispatcherPriority.Background);
        }
    }

    private void OnBackgroundLogBatch()
    {
        Interlocked.Exchange(ref _pendingDispatchFlag, 0);
        if (IsDisposed)
        {
            return;
        }

        _refreshScheduler.Request();
    }

    private void OnSourcesChanged(object? sender, EventArgs e)
    {
        if (IsDisposed)
        {
            return;
        }

        if (Dispatcher.UIThread.CheckAccess())
        {
            SyncSources();
        }
        else
        {
            Dispatcher.UIThread.Post(SyncSources);
        }
    }

    private void OnCollectorPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (IsDisposed ||
            e.PropertyName is not (nameof(ConsoleLogCollectorService.IsPaused) or nameof(ConsoleLogCollectorService.IsActivelyCapturing)))
        {
            return;
        }

        if (Dispatcher.UIThread.CheckAccess())
        {
            RaiseCaptureStateChanged();
        }
        else
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (!IsDisposed)
                {
                    RaiseCaptureStateChanged();
                }
            });
        }
    }

    private bool HasNonLevelFilters => Filter.HasActiveFilter || FilterChips.Count > 0;

    private void OnSettingsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DevToolsSettingsService.ConsoleAvaloniaLoggerMinLevel))
        {
            RaisePropertyChanged(nameof(AvaloniaLoggerMinLevel));
        }
        else if (e.PropertyName == nameof(DevToolsSettingsService.ConsoleCaptureAvaloniaLogger))
        {
            RaisePropertyChanged(nameof(IsAvaloniaLoggerEnabled));
        }
        else if (e.PropertyName == nameof(DevToolsSettingsService.ConsoleGroupDuplicates))
        {
            RaisePropertyChanged(nameof(GroupDuplicates));
        }
        else if (e.PropertyName == nameof(DevToolsSettingsService.ConsoleCaptureFilter))
        {
            RaisePropertyChanged(nameof(CaptureFilter));
            RaisePropertyChanged(nameof(HasActiveCaptureFilter));
        }
    }

    private void OnFilterChanged(object? sender, EventArgs e)
    {
        _filterDebouncer.Trigger();
    }

    private void ApplyFilterNow()
    {
        if (IsDisposed)
        {
            return;
        }

        var chips = FilterChips.Count > 0 ? FilterChips.Select(static item => item.Chip).ToList() : null;
        _activeQuery = ConsoleLogQueryParser.Parse(
            Filter.FilterText,
            Filter.UseCaseSensitive,
            Filter.UseWholeWord,
            Filter.UseRegex,
            chips,
            Filter);
        Volatile.Write(ref _needsFullReset, 1);
        RaisePropertyChanged(nameof(HasActiveFilters));
        SyncFromCollector();
    }

    private void SyncFromCollector()
    {
        if (IsDisposed)
        {
            return;
        }

        if (Interlocked.Exchange(ref _needsFullReset, 0) != 0 || _lastAppliedSequenceId == 0)
        {
            RebuildAllRows();
            return;
        }

        Span<int> allLevelCounts = stackalloc int[ConsoleLogCollectorService.LevelCount];
        Span<long> maxEvictedByLevel = stackalloc long[ConsoleLogCollectorService.LevelCount];
        _session.LogCollector.CopySince(
            _lastAppliedSequenceId,
            _scratchRecords,
            allLevelCounts,
            maxEvictedByLevel,
            out var updatedTail,
            out var latestSeq,
            out var requiresFullReset,
            _snapshotScratch);

        if (requiresFullReset)
        {
            RebuildAllRows();
            return;
        }

        var anyLevelEvicted = false;
        var anyVisibleLevelEvicted = false;
        var highestEvictedVisibleSeq = 0L;
        for (var i = 0; i < ConsoleLogCollectorService.LevelCount; i++)
        {
            if (maxEvictedByLevel[i] > _lastMaxEvictedByLevel[i])
            {
                anyLevelEvicted = true;
                if (_levelEnabled[i])
                {
                    anyVisibleLevelEvicted = true;
                    if (maxEvictedByLevel[i] > highestEvictedVisibleSeq)
                    {
                        highestEvictedVisibleSeq = maxEvictedByLevel[i];
                    }
                }
            }
        }

        var tailUpdated = false;
        if (updatedTail is not null &&
            Rows.Count > 0 &&
            Rows[^1].SequenceId == updatedTail.SequenceId &&
            Rows[^1].RepeatCount != updatedTail.RepeatCount)
        {
            Rows[^1].UpdateFromCoalesced(updatedTail);
            tailUpdated = true;
        }

        _lastAppliedSequenceId = latestSeq;
        var newTotal = _session.LogCollector.Count;
        if (_scratchRecords.Count == 0 && !anyLevelEvicted && newTotal == _totalSnapshotCount)
        {
            if (tailUpdated)
            {
                UpdateTelemetrySummary();
            }

            return;
        }

        var evictedAnyRows = false;
        if (anyVisibleLevelEvicted)
        {
            evictedAnyRows = EvictRows(maxEvictedByLevel, highestEvictedVisibleSeq);
        }

        if (HasNonLevelFilters)
        {
            if (anyLevelEvicted)
            {
                for (var level = 0; level < ConsoleLogCollectorService.LevelCount; level++)
                {
                    var maxEvicted = maxEvictedByLevel[level];
                    if (maxEvicted <= _lastMaxEvictedByLevel[level])
                    {
                        continue;
                    }

                    var queue = _filteredLevelQueues[level];
                    while (queue.Count > 0 && queue.Peek() <= maxEvicted)
                    {
                        queue.Dequeue();
                        _levelCounts[level]--;
                    }
                }
            }
        }
        else
        {
            allLevelCounts.CopyTo(_levelCounts);
        }

        maxEvictedByLevel.CopyTo(_lastMaxEvictedByLevel);

        var findActive = _isFindBarOpen && !string.IsNullOrEmpty(_findQuery);
        var findComparison = _findCaseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        _scratchRows.Clear();

        foreach (var record in _scratchRecords)
        {
            if (HasNonLevelFilters)
            {
                if (!_activeQuery.MatchesNonLevel(record))
                {
                    continue;
                }

                _filteredLevelQueues[(int)record.Level].Enqueue(record.SequenceId);
                _levelCounts[(int)record.Level]++;
            }

            if (!_levelEnabled[(int)record.Level] || !_activeQuery.MatchesLevelClauses(record))
            {
                continue;
            }

            var row = CreateRow(record, initiallyExpanded: _expandedSequenceIds.Contains(record.SequenceId));
            if (findActive && MatchesFind(row, _findQuery, findComparison))
            {
                row.IsFindMatch = true;
                _findMatchRows.Add(row);
            }

            _scratchRows.Add(row);
        }

        var addedAny = _scratchRows.Count > 0;
        if (addedAny)
        {
            Rows.AddRange(_scratchRows);
            _scratchRows.Clear();
        }

        _totalSnapshotCount = newTotal;

        if (evictedAnyRows)
        {
            if (findActive)
            {
                RecomputeFindMatches(scrollToFirst: false);
            }
        }
        else if (findActive && addedAny)
        {
            if (_currentFindMatchIndex < 0 && _findMatchRows.Count > 0)
            {
                SetCurrentFindMatchIndex(0, scrollToRow: false);
            }
            else
            {
                RaiseFindStateChanged();
            }
        }

        RaiseAllLevelCounts();
        RaiseEmptyAndCommandStates();
        UpdateTelemetrySummary();
    }

    private bool EvictRows(Span<long> maxEvictedByLevel, long highestEvictedVisibleSeq)
    {
        _evictionRuns.Clear();
        var runStart = -1;
        var runCount = 0;

        var evictedExpanded = false;
        for (var i = 0; i < Rows.Count; i++)
        {
            var row = Rows[i];
            if (row.SequenceId > highestEvictedVisibleSeq)
            {
                break;
            }

            if (row.SequenceId <= maxEvictedByLevel[(int)row.Level])
            {
                if (_expandedSequenceIds.Remove(row.SequenceId))
                {
                    evictedExpanded = true;
                }

                row.Dispose();
                if (runStart < 0)
                {
                    runStart = i;
                    runCount = 1;
                }
                else
                {
                    runCount++;
                }
            }
            else if (runStart >= 0)
            {
                _evictionRuns.Add((runStart, runCount));
                runStart = -1;
                runCount = 0;
            }
        }

        if (runStart >= 0)
        {
            _evictionRuns.Add((runStart, runCount));
        }

        if (_evictionRuns.Count == 0)
        {
            return false;
        }

        if (_evictionRuns.Count <= MaxIncrementalEvictionRuns)
        {
            for (var i = _evictionRuns.Count - 1; i >= 0; i--)
            {
                var (start, count) = _evictionRuns[i];
                Rows.RemoveRange(start, count);
            }
        }
        else
        {
            _scratchRows.Clear();
            foreach (var row in Rows)
            {
                if (row.SequenceId > highestEvictedVisibleSeq || row.SequenceId > maxEvictedByLevel[(int)row.Level])
                {
                    _scratchRows.Add(row);
                }
            }

            Rows.ReplaceAll(_scratchRows);
            _scratchRows.Clear();
        }

        if (evictedExpanded)
        {
            RaiseExpandedStateChanged();
        }

        return true;
    }

    private void RebuildAllRows()
    {
        var previousSelectedSeq = SelectedRow?.SequenceId;
        DisposeAllRows();
        Array.Clear(_levelCounts);
        for (var i = 0; i < ConsoleLogCollectorService.LevelCount; i++)
        {
            _filteredLevelQueues[i].Clear();
        }

        _findMatchRows.Clear();
        _currentFindMatchIndex = -1;

        _session.LogCollector.CopySnapshot(_scratchRecords, _lastMaxEvictedByLevel, out var latestSeq, _snapshotScratch);
        _lastAppliedSequenceId = latestSeq;
        _totalSnapshotCount = _scratchRecords.Count;

        var trackFilteredQueue = HasNonLevelFilters;
        var survivingExpanded = _expandedSequenceIds.Count > 0 ? new HashSet<long>() : null;
        var findActive = _isFindBarOpen && !string.IsNullOrEmpty(_findQuery);
        var findComparison = _findCaseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        ConsoleLogRowViewModel? restoredSelection = null;
        _scratchRows.Clear();

        foreach (var record in _scratchRecords)
        {
            if (trackFilteredQueue)
            {
                if (!_activeQuery.MatchesNonLevel(record))
                {
                    continue;
                }

                _filteredLevelQueues[(int)record.Level].Enqueue(record.SequenceId);
            }

            _levelCounts[(int)record.Level]++;

            if (!_levelEnabled[(int)record.Level] || !_activeQuery.MatchesLevelClauses(record))
            {
                continue;
            }

            var isExpanded = _expandedSequenceIds.Contains(record.SequenceId);
            if (isExpanded && survivingExpanded is not null)
            {
                survivingExpanded.Add(record.SequenceId);
            }

            var row = CreateRow(record, initiallyExpanded: isExpanded);
            if (findActive && MatchesFind(row, _findQuery, findComparison))
            {
                row.IsFindMatch = true;
                _findMatchRows.Add(row);
            }

            if (previousSelectedSeq == record.SequenceId)
            {
                restoredSelection = row;
            }

            _scratchRows.Add(row);
        }

        Rows.ReplaceAll(_scratchRows);
        _scratchRows.Clear();

        if (survivingExpanded is not null)
        {
            _expandedSequenceIds.IntersectWith(survivingExpanded);
        }

        SelectedRow = restoredSelection;

        if (findActive && _findMatchRows.Count > 0)
        {
            SetCurrentFindMatchIndex(0, scrollToRow: false);
        }

        RaiseAllLevelCounts();
        RaiseExpandedStateChanged();
        RaiseEmptyAndCommandStates();
        RaiseFindStateChanged();
        UpdateTelemetrySummary();
    }

    private ConsoleLogRowViewModel CreateRow(DevToolsLogRecord record, bool initiallyExpanded) =>
        new(
            record,
            OnRowExpandedChanged,
            (level, isExclude) => AddFilterChip(new ConsoleFilterChip(ConsoleFilterChipKind.Level, string.Empty, level.ToString(), isExclude)),
            (source, isExclude) => AddFilterChip(new ConsoleFilterChip(ConsoleFilterChipKind.Source, string.Empty, source, isExclude)),
            (category, isExclude) => AddFilterChip(new ConsoleFilterChip(ConsoleFilterChipKind.Category, string.Empty, category, isExclude)),
            (key, value, isExclude) => AddFilterChip(new ConsoleFilterChip(ConsoleFilterChipKind.Property, key, value, isExclude)),
            CopyTextWithFeedback,
            _locateElementAction,
            initiallyExpanded,
            _session.SourceNavigationService);

    private void OnRowExpandedChanged(ConsoleLogRowViewModel row, bool isExpanded)
    {
        if (isExpanded)
        {
            if (IsAutoScrollEnabled)
            {
                IsAutoScrollEnabled = false;
            }

            _expandedSequenceIds.Add(row.SequenceId);
        }
        else
        {
            _expandedSequenceIds.Remove(row.SequenceId);
        }

        RaiseExpandedStateChanged();
    }

    private void CopyTextWithFeedback(string text, CopyFeedbackState? feedback)
    {
        if (feedback is not null)
        {
            feedback.CopyAsync(_clipboardProvider(), text, "Failed to copy console log content.")
                .Detach("Failed to copy console log content.");
        }
        else
        {
            _clipboardProvider()?.SetTextAsync(text).Detach("Failed to copy console log content.");
        }
    }

    private void ExportFilteredFile(DiagnosticExportFormat format, bool useFilePicker)
    {
        if (Rows.Count == 0)
        {
            return;
        }

        var records = new DevToolsLogRecord[Rows.Count];
        for (var i = 0; i < Rows.Count; i++)
        {
            records[i] = Rows[i].Record;
        }

        ExportFilteredFileAsync(records, format, useFilePicker).Detach("Failed to export console logs file.");
    }

    private async Task ExportFilteredFileAsync(
        DevToolsLogRecord[] records,
        DiagnosticExportFormat format,
        bool useFilePicker)
    {
        var result = await _session.AiExportService.ExportConsoleFileAsync(records, format, useFilePicker);
        if (result is null || IsDisposed)
        {
            return;
        }

        await CopyFeedback.CopyFileExportPathAsync(_clipboardProvider(), result, "Failed to copy exported console logs file path.");
    }

    private void CopyFiltered()
    {
        CopyConsoleLogs(errorsAndWarningsOnly: false);
    }

    private void CopyErrorsAndWarnings()
    {
        CopyConsoleLogs(errorsAndWarningsOnly: true);
    }

    private void CopyConsoleLogs(bool errorsAndWarningsOnly)
    {
        if (Rows.Count == 0)
        {
            return;
        }

        var records = new DevToolsLogRecord[Rows.Count];
        for (var i = 0; i < Rows.Count; i++)
        {
            records[i] = Rows[i].Record;
        }

        var result = _session.AiExportService.ExportConsoleLogs(
            records,
            BuildExportScopeDescription(),
            errorsAndWarningsOnly);
        CopyFeedback.CopyAiResultAsync(_clipboardProvider(), result, "Failed to copy filtered console logs.")
            .Detach("Failed to copy filtered console logs.");
    }

    private string BuildExportScopeDescription()
    {
        var parts = new List<string>(5);
        var disabledLevels = new List<string>();
        string[] levelNames = ["Verbose", "Debug", "Info", "Warning", "Error", "Fatal"];
        for (var i = 0; i < _levelEnabled.Length; i++)
        {
            if (!_levelEnabled[i])
            {
                disabledLevels.Add(levelNames[i]);
            }
        }

        if (disabledLevels.Count > 0)
        {
            parts.Add($"Hidden levels: {string.Join(", ", disabledLevels)}");
        }

        var disabledSources = SourceItems.Where(static s => !s.IsEnabled).Select(static s => s.DisplayName).ToList();
        if (disabledSources.Count > 0)
        {
            parts.Add($"Hidden sources: {string.Join(", ", disabledSources)}");
        }

        if (FilterChips.Count > 0)
        {
            parts.Add($"Chips: {string.Join(", ", FilterChips.Select(static c => c.DisplayText))}");
        }

        if (Filter.HasActiveFilter)
        {
            parts.Add($"Filter: {Filter.FilterText}");
        }

        return parts.Count > 0 ? string.Join("; ", parts) : "All captured Console logs";
    }

    private void SetLevelEnabled(DevToolsLogLevel level, bool enabled)
    {
        var index = (int)level;
        if (_levelEnabled[index] == enabled)
        {
            return;
        }

        _levelEnabled[index] = enabled;
        RaiseLevelProperty(level);
        RaisePropertyChanged(nameof(HasActiveFilters));
        ApplyFilterNow();
    }

    private void RaiseLevelProperty(DevToolsLogLevel level)
    {
        switch (level)
        {
            case DevToolsLogLevel.Verbose:
                RaisePropertyChanged(nameof(ShowVerbose));
                break;
            case DevToolsLogLevel.Debug:
                RaisePropertyChanged(nameof(ShowDebug));
                break;
            case DevToolsLogLevel.Information:
                RaisePropertyChanged(nameof(ShowInformation));
                break;
            case DevToolsLogLevel.Warning:
                RaisePropertyChanged(nameof(ShowWarning));
                break;
            case DevToolsLogLevel.Error:
                RaisePropertyChanged(nameof(ShowError));
                break;
            case DevToolsLogLevel.Fatal:
                RaisePropertyChanged(nameof(ShowFatal));
                break;
        }
    }

    private void RaiseAllLevelProperties()
    {
        RaisePropertyChanged(nameof(ShowVerbose));
        RaisePropertyChanged(nameof(ShowDebug));
        RaisePropertyChanged(nameof(ShowInformation));
        RaisePropertyChanged(nameof(ShowWarning));
        RaisePropertyChanged(nameof(ShowError));
        RaisePropertyChanged(nameof(ShowFatal));
        RaisePropertyChanged(nameof(HasActiveFilters));
    }

    private void RaiseAllLevelCounts()
    {
        RaisePropertyChanged(nameof(VerboseCount));
        RaisePropertyChanged(nameof(DebugCount));
        RaisePropertyChanged(nameof(InformationCount));
        RaisePropertyChanged(nameof(WarningCount));
        RaisePropertyChanged(nameof(ErrorCount));
        RaisePropertyChanged(nameof(FatalCount));
    }

    private void RaiseCaptureStateChanged()
    {
        RaisePropertyChanged(nameof(IsPaused));
        RaisePropertyChanged(nameof(IsActivelyCapturing));
        RaisePropertyChanged(nameof(PauseToolTip));
    }

    private void RaiseExpandedStateChanged()
    {
        RaisePropertyChanged(nameof(ExpandedCount));
        RaisePropertyChanged(nameof(HasExpandedRows));
        CollapseAllCommand.RaiseCanExecuteChanged();
    }

    private void RaiseEmptyAndCommandStates()
    {
        RaisePropertyChanged(nameof(IsEmpty));
        RaisePropertyChanged(nameof(EmptyStateText));
        ExportFilteredJsonlCommand.RaiseCanExecuteChanged();
        ExportFilteredTsvCommand.RaiseCanExecuteChanged();
        SaveFilteredLogsAsCommand.RaiseCanExecuteChanged();
        CopyFilteredCommand.RaiseCanExecuteChanged();
        CopyErrorsAndWarningsCommand.RaiseCanExecuteChanged();
    }

    private void UpdateTelemetrySummary()
    {
        var dropped = _session.LogCollector.DroppedCount;
        var summary = Rows.Count == _totalSnapshotCount ?
            $"{_totalSnapshotCount.ToString("N0", CultureInfo.InvariantCulture)} logs" :
            $"{Rows.Count.ToString("N0", CultureInfo.InvariantCulture)} / {_totalSnapshotCount.ToString("N0", CultureInfo.InvariantCulture)}";

        if (dropped > 0)
        {
            summary = $"{summary} (+{dropped.ToString("N0", CultureInfo.InvariantCulture)} evicted)";
        }

        TelemetrySummaryText = summary;
    }

    private void SyncSources()
    {
        var descriptors = _session.LogCollector.GetSourceDescriptors();
        for (var i = SourceItems.Count - 1; i >= 0; i--)
        {
            if (descriptors.All(d => !string.Equals(d.Name, SourceItems[i].Name, StringComparison.OrdinalIgnoreCase)))
            {
                SourceItems.RemoveAt(i);
            }
        }

        foreach (var descriptor in descriptors)
        {
            var existing = SourceItems.FirstOrDefault(item => string.Equals(item.Name, descriptor.Name, StringComparison.OrdinalIgnoreCase));
            if (existing is not null)
            {
                existing.SyncFrom(descriptor);
            }
            else
            {
                SourceItems.Add(new ConsoleSourceToggleItem(descriptor, _session.LogCollector.SetSourceEnabled));
            }
        }
    }

    private void ClearFindHighlights()
    {
        foreach (var row in _findMatchRows)
        {
            row.IsFindMatch = false;
            row.IsCurrentFindMatch = false;
        }

        _findMatchRows.Clear();
        _currentFindMatchIndex = -1;
        RaiseFindStateChanged();
    }

    private void RecomputeFindMatches(bool scrollToFirst)
    {
        ClearFindHighlights();
        if (!_isFindBarOpen || string.IsNullOrEmpty(_findQuery))
        {
            return;
        }

        var comparison = _findCaseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        foreach (var row in Rows)
        {
            if (MatchesFind(row, _findQuery, comparison))
            {
                row.IsFindMatch = true;
                _findMatchRows.Add(row);
            }
        }

        if (_findMatchRows.Count > 0)
        {
            SetCurrentFindMatchIndex(0, scrollToRow: scrollToFirst);
        }
        else
        {
            RaiseFindStateChanged();
        }
    }

    private void NavigateFindMatch(int delta)
    {
        if (_findMatchRows.Count == 0)
        {
            return;
        }

        var next = (_currentFindMatchIndex + delta) % _findMatchRows.Count;
        if (next < 0)
        {
            next += _findMatchRows.Count;
        }

        SetCurrentFindMatchIndex(next, scrollToRow: true);
    }

    private void SetCurrentFindMatchIndex(int index, bool scrollToRow)
    {
        if (_currentFindMatchIndex >= 0 && _currentFindMatchIndex < _findMatchRows.Count)
        {
            _findMatchRows[_currentFindMatchIndex].IsCurrentFindMatch = false;
        }

        _currentFindMatchIndex = index;
        if (index >= 0 && index < _findMatchRows.Count)
        {
            var row = _findMatchRows[index];
            row.IsCurrentFindMatch = true;
            if (scrollToRow)
            {
                SelectedRow = row;
                ScrollToRowRequested?.Invoke(this, row);
            }
        }

        RaiseFindStateChanged();
    }

    private void RaiseFindStateChanged()
    {
        RaisePropertyChanged(nameof(FindMatchCount));
        RaisePropertyChanged(nameof(CurrentFindMatchNumber));
        RaisePropertyChanged(nameof(FindMatchSummary));
        FindNextCommand.RaiseCanExecuteChanged();
        FindPreviousCommand.RaiseCanExecuteChanged();
    }

    private void DisposeAllRows()
    {
        foreach (var row in Rows)
        {
            row.Dispose();
        }

        Rows.Clear();
    }

    private static bool MatchesFind(ConsoleLogRowViewModel row, string query, StringComparison comparison)
    {
        var record = row.Record;
        if (record.Message.Contains(query, comparison) || row.SourceCategoryText.Contains(query, comparison))
        {
            return true;
        }

        if (record.Exception is { } ex &&
            (ex.GetType().Name.Contains(query, comparison) || ex.Message.Contains(query, comparison)))
        {
            return true;
        }

        if (record.Properties is { } props)
        {
            // Avoid IEnumerator<T> heap allocation on IReadOnlyList<T> in hot filter/find paths.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var i = 0; i < props.Count; i++)
            {
                var prop = props[i];
                if (prop.Key.Contains(query, comparison) ||
                    AvaloniaLogMessageFormatter.SafeFormatValue(prop.Value).Contains(query, comparison))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
