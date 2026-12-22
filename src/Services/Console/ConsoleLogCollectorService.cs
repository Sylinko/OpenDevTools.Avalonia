namespace OpenDevTools.Avalonia.Services.Console;

internal enum ConsoleLogChangeKind
{
    Added,
    Coalesced,
    Cleared,
    CapacityChanged,
    StateChanged,
}

internal sealed record ConsoleSourceDescriptor(
    string Name,
    string DisplayName,
    string? Description,
    bool IsBuiltIn,
    bool IsEnabled,
    bool IsRunning
);

internal sealed class ConsoleSnapshotScratch
{
    public readonly DevToolsLogRecord?[][] LevelSlices = [[], [], [], [], [], []];
    public readonly int[] SliceCounts = new int[6];
}

internal sealed class ConsoleLogCollectorService : ObservableObject, IDevToolsLogCollector, IDisposable
{
    internal const int LevelCount = 6;
    private const int InitialRingCapacity = 64;

    private readonly DevToolsSettingsService _settings;
    private readonly ConsoleOptions _options;
    private readonly Lock _syncLock = new();
    private readonly Lock _sourcesLock = new();

    private readonly AvaloniaLoggerLogSource _avaloniaSource;
    private readonly BuiltInSourceDescriptor[] _builtInSources;
    private readonly List<SourceEntry> _sources = [];
    private readonly LevelRing[] _rings;

    private int _maxCountPerLevel;
    private int _lastWrittenLevel = -1;
    private long _lastWrittenSequenceId;
    private long _lastClearSequenceId;
    private long _nextSequenceId;
    private long _totalCapturedCount;
    private volatile bool _isPaused;
    private bool _groupDuplicates;
    private volatile CaptureFilter _captureFilter;
    private volatile bool _isDevToolsWindowOpen;
    private volatile bool _isDisposed;

    public ConsoleLogCollectorService(DevToolsSettingsService settings, ConsoleOptions options)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _options = options ?? throw new ArgumentNullException(nameof(options));

        _maxCountPerLevel = Math.Clamp(
            _settings.ConsoleMaxLogCount,
            DevToolsSettingsService.MinConsoleMaxLogCount,
            DevToolsSettingsService.MaxConsoleMaxLogCount);
        _rings = new LevelRing[LevelCount];
        for (var i = 0; i < LevelCount; i++)
        {
            _rings[i] = new LevelRing();
        }

        _groupDuplicates = _settings.ConsoleGroupDuplicates;
        _captureFilter = CaptureFilter.Parse(_settings.ConsoleCaptureFilter);

        _avaloniaSource = new AvaloniaLoggerLogSource(_settings.ConsoleAvaloniaLoggerMinLevel, _captureFilter);
        _builtInSources =
        [
            new(
                _avaloniaSource,
                nameof(DevToolsSettingsService.ConsoleCaptureAvaloniaLogger),
                () => _settings.ConsoleCaptureAvaloniaLogger,
                enabled => _settings.ConsoleCaptureAvaloniaLogger = enabled),
            new(
                new SystemTraceLogSource(),
                nameof(DevToolsSettingsService.ConsoleCaptureSystemTrace),
                () => _settings.ConsoleCaptureSystemTrace,
                enabled => _settings.ConsoleCaptureSystemTrace = enabled),
            new(
                new StandardOutputLogSource(),
                nameof(DevToolsSettingsService.ConsoleCaptureStandardOutput),
                () => _settings.ConsoleCaptureStandardOutput,
                enabled => _settings.ConsoleCaptureStandardOutput = enabled),
            new(
                new UnobservedTaskExceptionLogSource(),
                nameof(DevToolsSettingsService.ConsoleCaptureUnobservedTaskExceptions),
                () => _settings.ConsoleCaptureUnobservedTaskExceptions,
                enabled => _settings.ConsoleCaptureUnobservedTaskExceptions = enabled),
        ];

        foreach (var builtIn in _builtInSources)
        {
            _sources.Add(new SourceEntry(builtIn.Source, isBuiltIn: true, builtIn.IsEnabledGetter()));
        }

        foreach (var customSource in _options.Sources)
        {
            // Host code may add null entries to the public IList<IDevToolsLogSource> despite NRT annotations.
            // ReSharper disable once ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract
            if (customSource is null)
            {
                continue;
            }

            if (!_sources.Any(entry => ReferenceEquals(entry.Source, customSource)))
            {
                _sources.Add(new SourceEntry(customSource, isBuiltIn: false, isEnabled: true));
            }
        }

        _settings.PropertyChanged += OnSettingsPropertyChanged;
        UpdateSourceStates();
    }

    public event Action<ConsoleLogChangeKind, DevToolsLogRecord?>? LogsChanged;

    public event EventHandler? SourcesChanged;

    public bool IsPaused
    {
        get => _isPaused;
        set
        {
            var changed = false;
            lock (_syncLock)
            {
                if (_isPaused != value)
                {
                    _isPaused = value;
                    changed = true;
                }
            }

            if (changed)
            {
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(IsActivelyCapturing));
                LogsChanged?.Invoke(ConsoleLogChangeKind.StateChanged, null);
            }
        }
    }

    public bool ShouldCapture => !_isDisposed && (_options.CaptureOnAttach || _isDevToolsWindowOpen);

    public bool IsActivelyCapturing => ShouldCapture && !IsPaused;

    public int MaxCount
    {
        get
        {
            lock (_syncLock)
            {
                return _maxCountPerLevel;
            }
        }
        set
        {
            var clamped = Math.Clamp(value, DevToolsSettingsService.MinConsoleMaxLogCount, DevToolsSettingsService.MaxConsoleMaxLogCount);
            if (!ResizeRings(clamped))
            {
                return;
            }

            RaisePropertyChanged();
            LogsChanged?.Invoke(ConsoleLogChangeKind.CapacityChanged, null);
        }
    }

    public int Count
    {
        get
        {
            lock (_syncLock)
            {
                var total = 0;
                for (var i = 0; i < LevelCount; i++)
                {
                    total += _rings[i].Count;
                }

                return total;
            }
        }
    }

    public long TotalCapturedCount
    {
        get
        {
            lock (_syncLock)
            {
                return _totalCapturedCount;
            }
        }
    }

    public long DroppedCount
    {
        get
        {
            lock (_syncLock)
            {
                var dropped = 0L;
                for (var i = 0; i < LevelCount; i++)
                {
                    dropped += _rings[i].DroppedCount;
                }

                return dropped;
            }
        }
    }

    public IReadOnlyList<IDevToolsLogSource> Sources
    {
        get
        {
            lock (_sourcesLock)
            {
                var snapshot = new IDevToolsLogSource[_sources.Count];
                for (var i = 0; i < _sources.Count; i++)
                {
                    snapshot[i] = _sources[i].Source;
                }

                return snapshot;
            }
        }
    }

    public IReadOnlyList<ConsoleSourceDescriptor> GetSourceDescriptors()
    {
        lock (_sourcesLock)
        {
            var descriptors = new ConsoleSourceDescriptor[_sources.Count];
            for (var i = 0; i < _sources.Count; i++)
            {
                var entry = _sources[i];
                descriptors[i] = new ConsoleSourceDescriptor(
                    entry.Source.Name,
                    entry.Source.DisplayName,
                    entry.Source.Description,
                    entry.IsBuiltIn,
                    entry.IsEnabled,
                    entry.Source.IsRunning);
            }

            return descriptors;
        }
    }

    public void SetSourceEnabled(string name, bool enabled)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        foreach (var builtIn in _builtInSources)
        {
            if (string.Equals(builtIn.Source.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                builtIn.SetEnabled(enabled);
                return;
            }
        }

        var changed = false;
        lock (_sourcesLock)
        {
            foreach (var entry in _sources)
            {
                if (!entry.IsBuiltIn && string.Equals(entry.Source.Name, name, StringComparison.OrdinalIgnoreCase) && entry.IsEnabled != enabled)
                {
                    entry.IsEnabled = enabled;
                    changed = true;
                }
            }
        }

        if (changed)
        {
            UpdateSourceStates();
            SourcesChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void SetDevToolsWindowOpen(bool isOpen)
    {
        if (_isDevToolsWindowOpen == isOpen)
        {
            return;
        }

        _isDevToolsWindowOpen = isOpen;
        UpdateSourceStates();
        RaisePropertyChanged(nameof(ShouldCapture));
        RaisePropertyChanged(nameof(IsActivelyCapturing));
        LogsChanged?.Invoke(ConsoleLogChangeKind.StateChanged, null);
    }

    public void Write(DevToolsLogRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        if (!ShouldCapture || _isPaused)
        {
            return;
        }

        var source = string.IsNullOrWhiteSpace(record.Source) ? "App" : record.Source;
        if (!_captureFilter.IsAllowedPair(source, '/', record.Category))
        {
            return;
        }

        var timestamp = record.Timestamp == default ? DateTimeOffset.UtcNow : record.Timestamp.ToUniversalTime();
        var threadId = record.ThreadId <= 0 ? Environment.CurrentManagedThreadId : record.ThreadId;
        var level = (int)record.Level is >= 0 and < LevelCount ? record.Level : DevToolsLogLevel.Information;
        var levelIndex = (int)level;
        var propsSnapshot = SnapshotProperties(record.Properties);

        DevToolsLogRecord stamped;
        var isCoalesced = false;
        lock (_syncLock)
        {
            if (!ShouldCapture || _isPaused)
            {
                return;
            }

            var ring = _rings[levelIndex];
            if (_groupDuplicates &&
                _lastWrittenLevel == levelIndex &&
                ring.Tail is { } tail &&
                tail.SequenceId == _lastWrittenSequenceId &&
                CanCoalesce(tail, level, source, record.Category, record.Message, record.Exception, propsSnapshot))
            {
                stamped = tail with
                {
                    RepeatCount = tail.RepeatCount + 1,
                    LastTimestamp = timestamp,
                };
                ring.ReplaceTail(stamped);
                _totalCapturedCount++;
                isCoalesced = true;
            }
            else
            {
                stamped = AppendNewRecordLocked(ring, record, timestamp, level, levelIndex, source, propsSnapshot, threadId);
            }
        }

        LogsChanged?.Invoke(isCoalesced ? ConsoleLogChangeKind.Coalesced : ConsoleLogChangeKind.Added, stamped);
    }

    public void Log(
        DevToolsLogLevel level,
        string message,
        string source = "App",
        string? category = null,
        Exception? exception = null,
        IReadOnlyList<KeyValuePair<string, object?>>? properties = null,
        object? visualSource = null)
    {
        Write(
            new DevToolsLogRecord
            {
                Timestamp = DateTimeOffset.UtcNow,
                Level = level,
                Source = source,
                Category = category,
                Message = message,
                Exception = exception,
                Properties = properties,
                VisualSource = visualSource is not null ? new WeakReference<object>(visualSource) : null,
                ThreadId = Environment.CurrentManagedThreadId,
            });
    }

    public IDisposable RegisterSource(IDevToolsLogSource source)
    {
        ArgumentNullException.ThrowIfNull(source);

        var added = false;
        lock (_sourcesLock)
        {
            if (_isDisposed)
            {
                return Disposable.Empty;
            }

            if (!_sources.Any(entry => ReferenceEquals(entry.Source, source)))
            {
                _sources.Add(new SourceEntry(source, isBuiltIn: false, isEnabled: true));
                added = true;
            }
        }

        if (added)
        {
            UpdateSourceStates();
            SourcesChanged?.Invoke(this, EventArgs.Empty);
        }

        return Disposable.Create(() => UnregisterSource(source));
    }

    public bool UnregisterSource(IDevToolsLogSource source)
    {
        ArgumentNullException.ThrowIfNull(source);

        var removed = false;
        lock (_sourcesLock)
        {
            for (var i = 0; i < _sources.Count; i++)
            {
                if (ReferenceEquals(_sources[i].Source, source) && !_sources[i].IsBuiltIn)
                {
                    _sources.RemoveAt(i);
                    removed = true;
                    break;
                }
            }
        }

        if (removed)
        {
            source.Stop();
            SourcesChanged?.Invoke(this, EventArgs.Empty);
        }

        return removed;
    }

    public void Clear()
    {
        lock (_syncLock)
        {
            _lastClearSequenceId = _nextSequenceId;
            _lastWrittenLevel = -1;
            _lastWrittenSequenceId = 0;
            for (var i = 0; i < LevelCount; i++)
            {
                _rings[i].Clear();
            }
        }

        LogsChanged?.Invoke(ConsoleLogChangeKind.Cleared, null);
    }

    public void CopySnapshot(List<DevToolsLogRecord> destination, out long latestSequenceId)
    {
        Span<long> maxEvictedByLevel = stackalloc long[LevelCount];
        CopySnapshot(destination, maxEvictedByLevel, out latestSequenceId, scratch: null);
    }

    public void CopySnapshot(
        List<DevToolsLogRecord> destination,
        Span<long> maxEvictedByLevel,
        out long latestSequenceId,
        ConsoleSnapshotScratch? scratch = null)
    {
        ArgumentNullException.ThrowIfNull(destination);
        destination.Clear();
        var work = scratch ?? new ConsoleSnapshotScratch();

        lock (_syncLock)
        {
            latestSequenceId = _nextSequenceId;
            for (var i = 0; i < LevelCount; i++)
            {
                var ring = _rings[i];
                if (i < maxEvictedByLevel.Length)
                {
                    maxEvictedByLevel[i] = ring.MaxEvictedSequenceId;
                }

                work.SliceCounts[i] = ring.CopyLogicalSliceTo(0, ref work.LevelSlices[i]);
            }
        }

        MergeSlicesChronologically(work, destination);
    }

    public void CopySince(
        long afterSequenceId,
        List<DevToolsLogRecord> destination,
        Span<int> allLevelCounts,
        Span<long> maxEvictedByLevel,
        out DevToolsLogRecord? updatedTail,
        out long latestSequenceId,
        out bool requiresFullReset,
        ConsoleSnapshotScratch? scratch = null)
    {
        ArgumentNullException.ThrowIfNull(destination);
        destination.Clear();
        updatedTail = null;
        var work = scratch ?? new ConsoleSnapshotScratch();
        var needsMerge = false;

        lock (_syncLock)
        {
            latestSequenceId = _nextSequenceId;
            var totalCount = 0;
            for (var i = 0; i < LevelCount; i++)
            {
                var ring = _rings[i];
                totalCount += ring.Count;
                if (i < allLevelCounts.Length)
                {
                    allLevelCounts[i] = ring.Count;
                }

                if (i < maxEvictedByLevel.Length)
                {
                    maxEvictedByLevel[i] = ring.MaxEvictedSequenceId;
                }
            }

            if (totalCount == 0)
            {
                requiresFullReset = afterSequenceId != 0;
                return;
            }

            if (afterSequenceId <= 0 || afterSequenceId > latestSequenceId || afterSequenceId <= _lastClearSequenceId)
            {
                requiresFullReset = true;
                for (var i = 0; i < LevelCount; i++)
                {
                    work.SliceCounts[i] = _rings[i].CopyLogicalSliceTo(0, ref work.LevelSlices[i]);
                }

                needsMerge = true;
            }
            else
            {
                requiresFullReset = false;
                for (var i = 0; i < LevelCount; i++)
                {
                    var ring = _rings[i];
                    var firstNew = ring.FindFirstIndexGreaterThan(afterSequenceId);
                    if (updatedTail is null &&
                        firstNew > 0 &&
                        ring.GetAt(firstNew - 1) is { } prev &&
                        prev.SequenceId == afterSequenceId)
                    {
                        updatedTail = prev;
                    }

                    var copied = ring.CopyLogicalSliceTo(firstNew, ref work.LevelSlices[i]);
                    work.SliceCounts[i] = copied;
                    if (copied > 0)
                    {
                        needsMerge = true;
                    }
                }
            }
        }

        if (needsMerge)
        {
            MergeSlicesChronologically(work, destination);
        }
    }

    public void Dispose()
    {
        List<SourceEntry> snapshot;
        lock (_syncLock)
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            _lastWrittenLevel = -1;
            _lastWrittenSequenceId = 0;
            for (var i = 0; i < LevelCount; i++)
            {
                _rings[i].Clear();
            }
        }

        _settings.PropertyChanged -= OnSettingsPropertyChanged;

        lock (_sourcesLock)
        {
            snapshot = [.. _sources];
            _sources.Clear();
        }

        foreach (var entry in snapshot)
        {
            try
            {
                entry.Source.Stop();
                if (entry.IsBuiltIn)
                {
                    entry.Source.Dispose();
                }
            }
            catch
            {
                // Ensure teardown continues for all remaining sources.
            }
        }
    }

    private bool ResizeRings(int newCapacity)
    {
        lock (_syncLock)
        {
            if (_maxCountPerLevel == newCapacity)
            {
                return false;
            }

            _maxCountPerLevel = newCapacity;
            for (var i = 0; i < LevelCount; i++)
            {
                _rings[i].Resize(newCapacity);
            }

            if (_lastWrittenLevel >= 0 &&
                (_rings[_lastWrittenLevel].Tail is not { } tail || tail.SequenceId != _lastWrittenSequenceId))
            {
                _lastWrittenLevel = -1;
                _lastWrittenSequenceId = 0;
            }

            return true;
        }
    }

    private void UpdateSourceStates()
    {
        var shouldRunGlobal = ShouldCapture;
        List<(IDevToolsLogSource Source, bool IsEnabled)> snapshot;
        lock (_sourcesLock)
        {
            snapshot = new List<(IDevToolsLogSource Source, bool IsEnabled)>(_sources.Count);
            foreach (var entry in _sources)
            {
                snapshot.Add((entry.Source, entry.IsEnabled));
            }
        }

        foreach (var (source, isEnabled) in snapshot)
        {
            var shouldRun = shouldRunGlobal && isEnabled;
            if (shouldRun && !source.IsRunning)
            {
                try
                {
                    source.Start(this);
                    if (_isDisposed)
                    {
                        source.Stop();
                    }
                }
                catch
                {
                    // Individual faulty sources must not prevent DevTools from attaching.
                }
            }
            else if (!shouldRun && source.IsRunning)
            {
                try
                {
                    source.Stop();
                }
                catch
                {
                    // Ensure teardown continues for remaining sources.
                }
            }
        }
    }

    private void OnSettingsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(DevToolsSettingsService.ConsoleMaxLogCount):
                MaxCount = _settings.ConsoleMaxLogCount;
                break;
            case nameof(DevToolsSettingsService.ConsoleAvaloniaLoggerMinLevel):
                _avaloniaSource.MinLevel = _settings.ConsoleAvaloniaLoggerMinLevel;
                break;
            case nameof(DevToolsSettingsService.ConsoleGroupDuplicates):
                lock (_syncLock)
                {
                    _groupDuplicates = _settings.ConsoleGroupDuplicates;
                }

                break;
            case nameof(DevToolsSettingsService.ConsoleCaptureFilter):
                var parsedFilter = CaptureFilter.Parse(_settings.ConsoleCaptureFilter);
                _captureFilter = parsedFilter;
                _avaloniaSource.CaptureFilter = parsedFilter;
                break;
            default:
                foreach (var builtIn in _builtInSources)
                {
                    if (e.PropertyName == builtIn.SettingsPropertyName)
                    {
                        SetBuiltInEnabled(builtIn.Source, builtIn.IsEnabledGetter());
                        break;
                    }
                }

                break;
        }
    }

    private DevToolsLogRecord AppendNewRecordLocked(
        LevelRing ring,
        DevToolsLogRecord record,
        DateTimeOffset timestamp,
        DevToolsLogLevel level,
        int levelIndex,
        string source,
        IReadOnlyList<KeyValuePair<string, object?>>? propsSnapshot,
        int threadId)
    {
        var sequenceId = ++_nextSequenceId;
        var stamped = record with
        {
            SequenceId = sequenceId,
            Timestamp = timestamp,
            Level = level,
            Source = source,
            Properties = propsSnapshot,
            ThreadId = threadId,
            RepeatCount = 1,
            LastTimestamp = null,
        };

        ring.Append(stamped, _maxCountPerLevel);
        _lastWrittenLevel = levelIndex;
        _lastWrittenSequenceId = sequenceId;
        _totalCapturedCount++;
        return stamped;
    }

    private static void MergeSlicesChronologically(ConsoleSnapshotScratch work, List<DevToolsLogRecord> destination)
    {
        var total = 0;
        var activeCount = 0;
        var singleActiveLevel = -1;
        for (var i = 0; i < LevelCount; i++)
        {
            var count = work.SliceCounts[i];
            if (count > 0)
            {
                total += count;
                activeCount++;
                singleActiveLevel = i;
            }
        }

        if (total == 0)
        {
            return;
        }

        if (destination.Capacity < total)
        {
            destination.Capacity = total;
        }

        if (activeCount == 1)
        {
            var slice = work.LevelSlices[singleActiveLevel];
            for (var i = 0; i < total; i++)
            {
                if (slice[i] is { } item)
                {
                    destination.Add(item);
                }
            }

            return;
        }

        Span<int> cursors = stackalloc int[LevelCount];
        Span<long> headSeqs = stackalloc long[LevelCount];
        for (var i = 0; i < LevelCount; i++)
        {
            headSeqs[i] = work.SliceCounts[i] > 0 && work.LevelSlices[i][0] is { } first ? first.SequenceId : long.MaxValue;
        }

        for (var emitted = 0; emitted < total; emitted++)
        {
            var bestLevel = -1;
            var bestSeq = long.MaxValue;
            for (var i = 0; i < LevelCount; i++)
            {
                var seq = headSeqs[i];
                if (seq < bestSeq)
                {
                    bestSeq = seq;
                    bestLevel = i;
                }
            }

            if (bestLevel < 0)
            {
                break;
            }

            var cursor = cursors[bestLevel];
            if (work.LevelSlices[bestLevel][cursor] is { } chosen)
            {
                destination.Add(chosen);
            }

            cursor++;
            cursors[bestLevel] = cursor;
            headSeqs[bestLevel] = cursor < work.SliceCounts[bestLevel] && work.LevelSlices[bestLevel][cursor] is { } next ?
                next.SequenceId :
                long.MaxValue;
        }
    }

    private static bool CanCoalesce(
        DevToolsLogRecord existing,
        DevToolsLogLevel level,
        string source,
        string? category,
        string message,
        Exception? exception,
        KeyValuePair<string, object?>[]? properties)
    {
        if (existing.Level != level ||
            !string.Equals(existing.Source, source, StringComparison.Ordinal) ||
            !string.Equals(existing.Category, category, StringComparison.Ordinal) ||
            !string.Equals(existing.Message, message, StringComparison.Ordinal))
        {
            return false;
        }

        var exMatches = (existing.Exception is null && exception is null) ||
            (existing.Exception is { } exA && exception is { } exB &&
                exA.GetType() == exB.GetType() &&
                string.Equals(exA.Message, exB.Message, StringComparison.Ordinal));
        if (!exMatches)
        {
            return false;
        }

        var existingCount = existing.Properties?.Count ?? 0;
        var incomingCount = properties?.Length ?? 0;
        if (existingCount != incomingCount)
        {
            return false;
        }

        if (existingCount == 0 || existing.Properties is null || properties is null)
        {
            return true;
        }

        for (var i = 0; i < existingCount; i++)
        {
            if (!string.Equals(existing.Properties[i].Key, properties[i].Key, StringComparison.Ordinal))
            {
                return false;
            }

            if (!SafePropertyValueEquals(existing.Properties[i].Value, properties[i].Value))
            {
                return false;
            }
        }

        return true;
    }

    private static bool SafePropertyValueEquals(object? a, object? b)
    {
        if (a is null || b is null)
        {
            return a is null && b is null;
        }

        if (a.GetType() != b.GetType())
        {
            return false;
        }

        return a switch
        {
            string s => string.Equals(s, (string)b, StringComparison.Ordinal),
            Uri u when u.GetType() == typeof(Uri) =>
                string.Equals(u.OriginalString, ((Uri)b).OriginalString, StringComparison.Ordinal),
            _ when AvaloniaLogMessageFormatter.IsPreservedScalar(a) => a.Equals(b),
            _ => false,
        };
    }

    private void SetBuiltInEnabled(IDevToolsLogSource builtIn, bool enabled)
    {
        var changed = false;
        lock (_sourcesLock)
        {
            foreach (var entry in _sources)
            {
                if (ReferenceEquals(entry.Source, builtIn) && entry.IsEnabled != enabled)
                {
                    entry.IsEnabled = enabled;
                    changed = true;
                    break;
                }
            }
        }

        if (changed)
        {
            UpdateSourceStates();
            SourcesChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private static KeyValuePair<string, object?>[]? SnapshotProperties(
        IReadOnlyList<KeyValuePair<string, object?>>? source)
    {
        if (source is null || source.Count == 0)
        {
            return null;
        }

        var totalCount = source.Count;
        var takeCount = Math.Min(totalCount, AvaloniaLogMessageFormatter.MaxPropertyCount);
        var omittedCount = totalCount - takeCount;
        var copy = new KeyValuePair<string, object?>[omittedCount > 0 ? takeCount + 1 : takeCount];
        for (var i = 0; i < takeCount; i++)
        {
            var pair = source[i];
            copy[i] = new KeyValuePair<string, object?>(
                pair.Key ?? string.Empty,
                AvaloniaLogMessageFormatter.NormalizePropertyValue(pair.Value));
        }

        if (omittedCount > 0)
        {
            copy[takeCount] = new KeyValuePair<string, object?>(
                AvaloniaLogMessageFormatter.TruncatedPropertiesKey,
                omittedCount);
        }

        return copy;
    }

    private sealed class LevelRing
    {
        private DevToolsLogRecord?[] _buffer = [];
        private int _head;

        public int Count { get; private set; }

        public long DroppedCount { get; private set; }

        public long MaxEvictedSequenceId { get; private set; }

        public DevToolsLogRecord? Tail =>
            Count > 0 ? _buffer[(_head + Count - 1) % _buffer.Length] : null;

        public DevToolsLogRecord? GetAt(int logicalIndex) =>
            _buffer[(_head + logicalIndex) % _buffer.Length];

        public void Append(DevToolsLogRecord item, int maxCapacity)
        {
            if (Count == _buffer.Length)
            {
                if (_buffer.Length < maxCapacity)
                {
                    var nextCapacity = _buffer.Length == 0 ?
                        Math.Min(InitialRingCapacity, maxCapacity) :
                        Math.Min(maxCapacity, (int)Math.Min(int.MaxValue, (long)_buffer.Length * 2));
                    GrowTo(nextCapacity);
                }
                else
                {
                    if (_buffer[_head] is { } evicted && evicted.SequenceId > MaxEvictedSequenceId)
                    {
                        MaxEvictedSequenceId = evicted.SequenceId;
                    }

                    _buffer[_head] = item;
                    _head = (_head + 1) % _buffer.Length;
                    DroppedCount++;
                    return;
                }
            }

            _buffer[(_head + Count) % _buffer.Length] = item;
            Count++;
        }

        public void ReplaceTail(DevToolsLogRecord updated)
        {
            if (Count > 0)
            {
                _buffer[(_head + Count - 1) % _buffer.Length] = updated;
            }
        }

        public void Clear()
        {
            if (_buffer.Length > 0)
            {
                Array.Clear(_buffer);
            }

            _head = 0;
            Count = 0;
            DroppedCount = 0;
            MaxEvictedSequenceId = 0;
        }

        public void Resize(int newCapacity)
        {
            if (Count == 0)
            {
                if (_buffer.Length > newCapacity)
                {
                    _buffer = [];
                }

                return;
            }

            if (newCapacity >= Count)
            {
                if (_buffer.Length > newCapacity)
                {
                    var newBuffer = new DevToolsLogRecord?[newCapacity];
                    CopyRangeTo(0, Count, newBuffer);
                    _buffer = newBuffer;
                    _head = 0;
                }

                return;
            }

            var dropCount = Count - newCapacity;
            if (GetAt(dropCount - 1) is { } lastEvicted && lastEvicted.SequenceId > MaxEvictedSequenceId)
            {
                MaxEvictedSequenceId = lastEvicted.SequenceId;
            }

            var shrunk = new DevToolsLogRecord?[newCapacity];
            CopyRangeTo(dropCount, newCapacity, shrunk);
            _buffer = shrunk;
            _head = 0;
            Count = newCapacity;
            DroppedCount += dropCount;
        }

        public int FindFirstIndexGreaterThan(long afterSequenceId)
        {
            if (Count == 0)
            {
                return 0;
            }

            if (GetAt(0)?.SequenceId > afterSequenceId)
            {
                return 0;
            }

            if (GetAt(Count - 1)?.SequenceId <= afterSequenceId)
            {
                return Count;
            }

            var low = 0;
            var high = Count - 1;
            while (low < high)
            {
                var mid = low + ((high - low) >> 1);
                var midSeq = GetAt(mid)?.SequenceId ?? 0;
                if (midSeq <= afterSequenceId)
                {
                    low = mid + 1;
                }
                else
                {
                    high = mid;
                }
            }

            return low;
        }

        public int CopyLogicalSliceTo(int logicalStart, ref DevToolsLogRecord?[] destination)
        {
            var length = Count - logicalStart;
            if (length <= 0)
            {
                return 0;
            }

            if (destination.Length < length)
            {
                destination = new DevToolsLogRecord?[length];
            }

            CopyRangeTo(logicalStart, length, destination);
            return length;
        }

        private void GrowTo(int newCapacity)
        {
            var newBuffer = new DevToolsLogRecord?[newCapacity];
            if (Count > 0)
            {
                CopyRangeTo(0, Count, newBuffer);
            }

            _buffer = newBuffer;
            _head = 0;
        }

        private void CopyRangeTo(int logicalStart, int length, DevToolsLogRecord?[] destination)
        {
            var startPhysical = (_head + logicalStart) % _buffer.Length;
            var firstPart = Math.Min(length, _buffer.Length - startPhysical);
            Array.Copy(_buffer, startPhysical, destination, 0, firstPart);
            var remaining = length - firstPart;
            if (remaining > 0)
            {
                Array.Copy(_buffer, 0, destination, firstPart, remaining);
            }
        }
    }

    private readonly record struct BuiltInSourceDescriptor(
        IDevToolsLogSource Source,
        string SettingsPropertyName,
        Func<bool> IsEnabledGetter,
        Action<bool> SetEnabled
    );

    private sealed class SourceEntry(IDevToolsLogSource source, bool isBuiltIn, bool isEnabled)
    {
        public IDevToolsLogSource Source { get; } = source;

        public bool IsBuiltIn { get; } = isBuiltIn;

        public bool IsEnabled { get; set; } = isEnabled;
    }
}
