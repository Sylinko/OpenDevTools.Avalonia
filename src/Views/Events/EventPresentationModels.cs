using System.Globalization;
using System.Windows.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using OpenDevTools.Avalonia.Common;
using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Controls.Timeline;
using OpenDevTools.Avalonia.Services.Events;
using OpenDevTools.Avalonia.Services.SourceMapping;

namespace OpenDevTools.Avalonia.Views.Events;

internal static class EventCategoryPalette
{
    private static readonly Dictionary<EventCategory, (Color Color, string ShortLabel, string DisplayName, int LaneIndex, string ScopeDescription)> InfoMap =
        new()
        {
            [EventCategory.Input] = (
                Color.FromRgb(0x3B, 0x82, 0xF6),
                "Inp",
                "Input",
                0,
                "Pointer, Keyboard, Text, Gestures & Drag/Drop"),
            [EventCategory.Focus] = (
                Color.FromRgb(0x10, 0xB9, 0x81),
                "Foc",
                "Focus",
                1,
                "Focus acquisition and loss"),
            [EventCategory.Control] = (
                Color.FromRgb(0xA8, 0x55, 0xF7),
                "Ctl",
                "Control",
                2,
                "Click, Selection, Scroll & Value events"),
            [EventCategory.Layout] = (
                Color.FromRgb(0x06, 0xB6, 0xD4),
                "Lay",
                "Layout",
                3,
                "SizeChanged, Viewport, BringIntoView & SnapPoints"),
            [EventCategory.Lifecycle] = (
                Color.FromRgb(0xEC, 0x48, 0x99),
                "Lfc",
                "Lifecycle",
                4,
                "Visual/Logical tree, TemplateApplied & Window lifecycle"),
            [EventCategory.Other] = (
                Color.FromRgb(0x94, 0xA3, 0xB8),
                "Oth",
                "Other",
                5,
                "Custom & uncategorized routed events"),
        };

    private static readonly Dictionary<EventCategory, ISolidColorBrush> BrushMap =
        InfoMap.ToDictionary(static kv => kv.Key, static kv => (ISolidColorBrush)new SolidColorBrush(kv.Value.Color));

    private static readonly Dictionary<EventCategory, DevToolTipContent> ToolTipMap =
        InfoMap.ToDictionary(
            static kv => kv.Key,
            static kv => new DevToolTipContent(
                kv.Value.DisplayName,
                kv.Value.ScopeDescription,
                "Click to toggle, right-click to solo",
                AccentDotBrush: BrushMap[kv.Key]));

    public static IReadOnlyList<TimelineLaneInfo> EventTimelineLanes { get; } =
        InfoMap.OrderBy(static kv => kv.Value.LaneIndex)
            .Select(static kv => new TimelineLaneInfo(kv.Key.ToString(), kv.Value.ShortLabel, kv.Value.Color, IsEnabled: true, ToolTip: ToolTipMap[kv.Key]))
            .ToArray();

    public static Color GetColor(EventCategory category) => InfoMap[category].Color;

    public static ISolidColorBrush GetBrush(EventCategory category) => BrushMap[category];

    public static string GetShortLabel(EventCategory category) => InfoMap[category].ShortLabel;

    public static string GetDisplayName(EventCategory category) => InfoMap[category].DisplayName;

    public static DevToolTipContent GetToolTip(EventCategory category) => ToolTipMap[category];

    public static int GetLaneIndex(EventCategory category) => InfoMap[category].LaneIndex;

    public static string FormatDuration(TimeSpan duration)
    {
        var totalMs = duration.TotalMilliseconds;
        if (totalMs >= 1.0)
        {
            return $"{totalMs.ToString("0.00", CultureInfo.InvariantCulture)} ms";
        }

        return $"{duration.TotalMicroseconds.ToString("0.#", CultureInfo.InvariantCulture)} μs";
    }

    public static string FormatOffsetMs(long startTicks, long originTicks)
    {
        var ms = StopwatchHelper.TicksToTimeSpan(startTicks - originTicks).TotalMilliseconds;
        if (ms < 0.05)
        {
            return "0.0ms";
        }

        if (ms >= 10_000.0)
        {
            return $"+{(ms / 1000.0).ToString("0.0", CultureInfo.InvariantCulture)}s";
        }

        if (ms >= 1000.0)
        {
            return $"+{(ms / 1000.0).ToString("0.00", CultureInfo.InvariantCulture)}s";
        }

        return $"+{ms.ToString("0.0", CultureInfo.InvariantCulture)}ms";
    }

    public static string FormatRoutesBadge(RoutingStrategies routes)
    {
        return FormatRoutes(routes, "T", "B", "D", "D");
    }

    public static string FormatRoutesFullName(RoutingStrategies routes)
    {
        return FormatRoutes(routes, "Tunnel", "Bubble", "Direct", "Direct");
    }

    private static string FormatRoutes(RoutingStrategies routes, string tunnel, string bubble, string direct, string fallback)
    {
        var hasTunnel = routes.HasFlag(RoutingStrategies.Tunnel);
        var hasBubble = routes.HasFlag(RoutingStrategies.Bubble);
        var hasDirect = routes.HasFlag(RoutingStrategies.Direct);

        return (hasTunnel, hasBubble, hasDirect) switch
        {
            (true, true, true) => $"{tunnel}, {bubble}, {direct}",
            (true, true, false) => $"{tunnel}, {bubble}",
            (true, false, true) => $"{tunnel}, {direct}",
            (true, false, false) => tunnel,
            (false, true, true) => $"{bubble}, {direct}",
            (false, true, false) => bubble,
            (false, false, true) => direct,
            _ => fallback,
        };
    }
}

internal sealed class RecordedEventRowViewModel(RecordedEventEntry entry, long originStopwatchTicks, string? roleBadgeText = null) : ObservableObject
{
    public const double SlowThresholdMs = 2.0;

    public RecordedEventEntry Entry { get; } = entry;

    public long OriginStopwatchTicks { get; } = originStopwatchTicks;

    public long SequenceId => Entry.SequenceId;

    public string RelativeTimeText { get; } = EventCategoryPalette.FormatOffsetMs(entry.StartStopwatchTicks, originStopwatchTicks);

    public string EventName => Entry.RoutedEvent.Name;

    public string OwnerAndEventName => $"{Entry.RoutedEvent.OwnerType.Name}.{Entry.RoutedEvent.Name}";

    public EventCategory Category => Entry.Category;

    public string CategoryShortLabel { get; } = EventCategoryPalette.GetShortLabel(entry.Category);

    public ISolidColorBrush CategoryBrush { get; } = EventCategoryPalette.GetBrush(entry.Category);

    public string SourceText => Entry.Source?.DisplayNameWithLiveness ?? "—";

    public bool IsSourceAlive => Entry.Source?.IsAlive == true;

    public string HandledByText => Entry.HandledBy?.DisplayNameWithLiveness ?? (Entry.IsHandled ? "(handled)" : string.Empty);

    public bool HasHandledBy => Entry.IsHandled || Entry.HandledBy is not null;

    public bool IsHandled => Entry.IsHandled;

    public string RoutesBadgeText { get; } = EventCategoryPalette.FormatRoutesBadge(entry.ObservedRoutes);

    public string RoutesToolTip { get; } = EventCategoryPalette.FormatRoutesFullName(entry.ObservedRoutes);

    public string DurationText => EventCategoryPalette.FormatDuration(Entry.Duration);

    public DevToolTipContent? DurationToolTip => Entry.IsCoalesced
        ? new DevToolTipContent(
            $"{Entry.RepeatCount.ToString(CultureInfo.InvariantCulture)} coalesced events",
            Detail: $"Peak: {EventCategoryPalette.FormatDuration(Entry.MaxEventDuration)}\n" +
                    $"Avg: {EventCategoryPalette.FormatDuration(Entry.AverageEventDuration)}\n" +
                    $"Total: {EventCategoryPalette.FormatDuration(Entry.TotalProcessingDuration)}\n" +
                    $"Span: {EventCategoryPalette.FormatDuration(Entry.SpanDuration)}",
            IsDetailMonospace: true)
        : null;

    public bool IsSlow => Entry.Duration.TotalMilliseconds >= SlowThresholdMs;

    public int RepeatCount => Entry.RepeatCount;

    public string RepeatBadgeText => $"×{Entry.RepeatCount.ToString(CultureInfo.InvariantCulture)}";

    public bool IsCoalesced => Entry.IsCoalesced;

    public string PayloadSummary => Entry.PayloadSummary ?? string.Empty;

    public bool HasPayloadSummary => !string.IsNullOrEmpty(Entry.PayloadSummary);

    public bool IsAlternateRow
    {
        get;
        set => SetProperty(ref field, value);
    }

    public string RoleBadgeText { get; } = roleBadgeText ?? string.Empty;

    public bool HasRoleBadge => RoleBadgeText.Length > 0;

    public bool IsHandledRole => string.Equals(RoleBadgeText, "Handled", StringComparison.Ordinal);

    public void RefreshFromEntry()
    {
        RaisePropertyChanged(nameof(DurationText));
        RaisePropertyChanged(nameof(DurationToolTip));
        RaisePropertyChanged(nameof(IsSlow));
        RaisePropertyChanged(nameof(RepeatCount));
        RaisePropertyChanged(nameof(RepeatBadgeText));
        RaisePropertyChanged(nameof(IsCoalesced));
        RaisePropertyChanged(nameof(PayloadSummary));
        RaisePropertyChanged(nameof(HasPayloadSummary));
        RaisePropertyChanged(nameof(SourceText));
        RaisePropertyChanged(nameof(IsSourceAlive));
        RaisePropertyChanged(nameof(HandledByText));
    }
}

internal sealed class EventHopViewModel
{
    public EventHopViewModel(
        EventRouteHop hop,
        int index,
        double durationRatio,
        bool isSourceHop,
        bool showPhaseHeader,
        bool isAlternateRow,
        SourceLocation? sourceLocation,
        bool canGoToSource)
    {
        TargetRef = hop.Target;
        StepNumber = (index + 1).ToString(CultureInfo.InvariantCulture);
        IsTunnel = hop.Route == RoutingStrategies.Tunnel;
        IsBubble = hop.Route == RoutingStrategies.Bubble;
        ShowPhaseHeader = showPhaseHeader;
        PhaseLabel = hop.Route switch
        {
            RoutingStrategies.Tunnel => "Tunnel",
            RoutingStrategies.Bubble => "Bubble",
            _ => "Direct",
        };
        PhaseHeaderText = PhaseLabel;
        PhaseIconKind = hop.Route switch
        {
            RoutingStrategies.Tunnel or RoutingStrategies.Bubble => DevIconKind.ArrowDown,
            _ => DevIconKind.ArrowRight,
        };
        TargetDescription = hop.Target.DisplayNameWithLiveness;
        IsTargetAlive = hop.Target.IsAlive;
        DurationText = EventCategoryPalette.FormatDuration(hop.Duration);
        DurationBarWidth = Math.Max(2.0, Math.Clamp(durationRatio, 0.0, 1.0) * 44.0);
        IsSlowHop = hop.Duration.TotalMilliseconds >= 1.0;
        DidHandle = hop.DidHandle;
        IsSourceHop = isSourceHop;
        IsAlternateRow = isAlternateRow;
        SourceLocation = sourceLocation;
        SourceLocationText = sourceLocation?.DisplayText ?? string.Empty;
        HasSourceLocation = sourceLocation is not null;
        CanGoToSource = canGoToSource;
    }

    public TrackedElementRef TargetRef { get; }

    public string StepNumber { get; }

    public string PhaseLabel { get; }

    public bool ShowPhaseHeader { get; }

    public string PhaseHeaderText { get; }

    public DevIconKind PhaseIconKind { get; }

    public bool IsTunnel { get; }

    public bool IsBubble { get; }

    public string TargetDescription { get; }

    public bool IsTargetAlive { get; }

    public string DurationText { get; }

    public double DurationBarWidth { get; }

    public bool IsSlowHop { get; }

    public bool DidHandle { get; }

    public bool IsSourceHop { get; }

    public bool IsAlternateRow { get; }

    public bool IsSourceOnly => IsSourceHop && !DidHandle;

    public bool IsHandledOnly => DidHandle && !IsSourceHop;

    public bool IsSourceAndHandled => IsSourceHop && DidHandle;

    public DevToolTipContent RowToolTip
    {
        get
        {
            var phaseBadge = PhaseLabel switch
            {
                "Tunnel" => "Tunnel ↓",
                "Bubble" => "Bubble ↓",
                _ => "Direct",
            };

            var (roleText, tone) = (DidHandle, IsSourceHop) switch
            {
                (true, true) => ("Source & Handled", DevToolTipTone.Warn),
                (true, false) => ("Handled", DevToolTipTone.Warn),
                (false, true) => ("Source", DevToolTipTone.Accent),
                _ => (null, DevToolTipTone.Default),
            };

            return new DevToolTipContent(
                Title: TargetDescription,
                Detail: HasSourceLocation ? SourceLocationText : "Source not available",
                Tone: tone,
                BadgeText: phaseBadge,
                IsDetailMonospace: HasSourceLocation,
                RoleText: roleText);
        }
    }

    public SourceLocation? SourceLocation { get; }

    public string SourceLocationText { get; }

    public bool HasSourceLocation { get; }

    public bool CanGoToSource { get; }
}

internal sealed class EventWaterfallViewModel : ObservableObject, IDisposable
{
    private readonly ISourceLocator _sourceLocator;
    private readonly ISourceNavigationService _sourceNavigation;
    private readonly Func<IClipboard?> _clipboardProvider;
    private readonly Action<object>? _locateTargetAction;
    private DispatcherTimer? _copiedResetTimer;
    private RecordedEventEntry? _entry;
    private SourceLocation? _sourceLocation;
    private SourceLocation? _handledByLocation;
    private bool _isDisposed;

    public EventWaterfallViewModel(
        ISourceLocator sourceLocator,
        ISourceNavigationService sourceNavigation,
        Func<IClipboard?> clipboardProvider,
        Action<object>? locateTargetAction)
    {
        _sourceLocator = sourceLocator ?? throw new ArgumentNullException(nameof(sourceLocator));
        _sourceNavigation = sourceNavigation ?? throw new ArgumentNullException(nameof(sourceNavigation));
        _clipboardProvider = clipboardProvider ?? throw new ArgumentNullException(nameof(clipboardProvider));
        _locateTargetAction = locateTargetAction;

        LocateSourceCommand = new RelayCommand(LocateSource, () => CanLocateSource);
        GoToSourceCommand = new RelayCommand(GoToSource, () => CanGoToSource);
        LocateHandledByCommand = new RelayCommand(LocateHandledBy, () => CanLocateHandledBy);
        GoToHandledBySourceCommand = new RelayCommand(GoToHandledBySource, () => CanGoToHandledBySource);
        LocateHopCommand = new RelayCommand<EventHopViewModel>(LocateHop);
        GoToHopSourceCommand = new RelayCommand<EventHopViewModel>(GoToHopSource);
        CopyForAiCommand = new RelayCommand(CopyForAi, () => _entry is not null);
    }

    public bool HasEntry => _entry is not null;

    public string EventTitle => _entry is not null
        ? $"{_entry.RoutedEvent.OwnerType.Name}.{_entry.RoutedEvent.Name}"
        : string.Empty;

    public string CategoryLabel => _entry is not null ? EventCategoryPalette.GetDisplayName(_entry.Category) : string.Empty;

    public ISolidColorBrush CategoryBrush => _entry is not null
        ? EventCategoryPalette.GetBrush(_entry.Category)
        : Brushes.Transparent;

    public bool IsHandled => _entry?.IsHandled == true;

    public bool IsUnhandled => _entry is not null && !_entry.IsHandled;

    public string StatusText => IsHandled ? "Handled" : "Unhandled";

    public string DurationText => _entry is not null
        ? _entry.IsCoalesced
            ? $"peak {EventCategoryPalette.FormatDuration(_entry.MaxEventDuration)}"
            : EventCategoryPalette.FormatDuration(_entry.Duration)
        : string.Empty;

    public string CoalescedSummaryText => _entry is { IsCoalesced: true } entry
        ? $"avg {EventCategoryPalette.FormatDuration(entry.AverageEventDuration)}, total {EventCategoryPalette.FormatDuration(entry.TotalProcessingDuration)}, span {EventCategoryPalette.FormatDuration(entry.SpanDuration)}"
        : string.Empty;

    public bool IsSlow => _entry is not null && _entry.Duration.TotalMilliseconds >= RecordedEventRowViewModel.SlowThresholdMs;

    public string TimestampText => _entry is not null
        ? _entry.StartTimestamp.ToLocalTime().ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture)
        : string.Empty;

    public string RoutesText => _entry is not null ? EventCategoryPalette.FormatRoutesBadge(_entry.ObservedRoutes) : string.Empty;

    public string RoutesToolTip => _entry is not null ? EventCategoryPalette.FormatRoutesFullName(_entry.ObservedRoutes) : string.Empty;

    public bool HasRepeat => _entry?.IsCoalesced == true;

    public string RepeatText => _entry is not null ? $"×{_entry.RepeatCount.ToString(CultureInfo.InvariantCulture)}" : string.Empty;

    public bool HasPayload => !string.IsNullOrEmpty(_entry?.PayloadSummary);

    public string PayloadSummary => _entry?.PayloadSummary ?? string.Empty;

    public string SourceDescription => _entry?.Source?.DisplayNameWithLiveness ?? "—";

    public DevToolTipContent SourceToolTip => new(
        "Source",
        "Click to locate in Elements",
        HasSourceLocation ? SourceLocationText : "Source not available",
        DevToolTipTone.Accent,
        IsDetailMonospace: HasSourceLocation);

    public bool CanLocateSource => _locateTargetAction is not null && _entry?.Source?.IsAlive == true;

    public string SourceLocationText => _sourceLocation?.DisplayText ?? string.Empty;

    public bool HasSourceLocation => _sourceLocation is not null;

    public bool CanGoToSource => _sourceLocation is not null && _sourceNavigation.CanOpen(_sourceLocation);

    public bool HasHandledBy => _entry?.HandledBy is not null;

    public bool IsHandledWithoutTarget => IsHandled && !HasHandledBy;

    public string HandledByDescription => _entry?.HandledBy?.DisplayNameWithLiveness ?? string.Empty;

    public DevToolTipContent HandledByToolTip => new(
        "Handled by",
        "Click to locate in Elements",
        HasHandledBySourceLocation ? HandledBySourceLocationText : "Source not available",
        DevToolTipTone.Warn,
        IsDetailMonospace: HasHandledBySourceLocation);

    public bool CanLocateHandledBy => _locateTargetAction is not null && _entry?.HandledBy?.IsAlive == true;

    public string HandledBySourceLocationText => _handledByLocation?.DisplayText ?? string.Empty;

    public bool HasHandledBySourceLocation => _handledByLocation is not null;

    public bool CanGoToHandledBySource => _handledByLocation is not null && _sourceNavigation.CanOpen(_handledByLocation);

    public IReadOnlyList<EventHopViewModel> Hops
    {
        get;
        private set => SetProperty(ref field, value);
    } = [];

    public string WaterfallHeaderText => _entry?.IsCoalesced == true ? "Route (Slowest Sample)" : "Route";

    public string HopCountText => _entry is not null
        ? $"{_entry.Hops.Count.ToString(CultureInfo.InvariantCulture)} {(_entry.Hops.Count == 1 ? "hop" : "hops")}"
        : string.Empty;

    public bool IsCopied
    {
        get;
        private set
        {
            if (SetProperty(ref field, value))
            {
                RaisePropertyChanged(nameof(CopyButtonLabel));
                RaisePropertyChanged(nameof(CopyButtonIconKind));
            }
        }
    }

    public string CopyButtonLabel => IsCopied ? "Copied" : "Copy for AI";

    public DevIconKind CopyButtonIconKind => IsCopied ? DevIconKind.Check : DevIconKind.Copy;

    public RelayCommand LocateSourceCommand { get; }

    public RelayCommand GoToSourceCommand { get; }

    public RelayCommand LocateHandledByCommand { get; }

    public RelayCommand GoToHandledBySourceCommand { get; }

    public ICommand LocateHopCommand { get; }

    public ICommand GoToHopSourceCommand { get; }

    public RelayCommand CopyForAiCommand { get; }

    public void SetEntry(RecordedEventEntry? entry)
    {
        _entry = entry;

        if (entry is null)
        {
            _sourceLocation = null;
            _handledByLocation = null;
            Hops = [];
        }
        else
        {
            // Lazily resolve source locations on selection only (never on the hot recording path).
            _sourceLocation = entry.Source?.ResolveSourceLocation(_sourceLocator);
            _handledByLocation = entry.HandledBy?.ResolveSourceLocation(_sourceLocator);

            long maxHopTicks = 0;
            var sourceHopIndex = -1;
            var fallbackSourceHopIndex = -1;
            for (var i = 0; i < entry.Hops.Count; i++)
            {
                var hop = entry.Hops[i];
                if (hop.DurationTicks > maxHopTicks)
                {
                    maxHopTicks = hop.DurationTicks;
                }

                // Prefer the first Bubble hop matching Source; fall back to the last Tunnel/Direct hop.
                if (entry.Source is not null && ReferenceEquals(hop.Target, entry.Source))
                {
                    if (hop.Route == RoutingStrategies.Bubble)
                    {
                        if (sourceHopIndex < 0)
                        {
                            sourceHopIndex = i;
                        }
                    }
                    else
                    {
                        fallbackSourceHopIndex = i;
                    }
                }
            }

            var canonicalSourceHopIndex = sourceHopIndex >= 0 ? sourceHopIndex : fallbackSourceHopIndex;
            var hopModels = new EventHopViewModel[entry.Hops.Count];
            var phaseRowIndex = 0;
            for (var i = 0; i < entry.Hops.Count; i++)
            {
                var hop = entry.Hops[i];
                var hopLoc = hop.Target.ResolveSourceLocation(_sourceLocator);
                var ratio = maxHopTicks > 0 ? (double)hop.DurationTicks / maxHopTicks : 0.0;
                var showPhaseHeader = hop.Route != RoutingStrategies.Direct && (i == 0 || entry.Hops[i - 1].Route != hop.Route);
                if (showPhaseHeader)
                {
                    phaseRowIndex = 0;
                }

                hopModels[i] = new EventHopViewModel(
                    hop,
                    i,
                    ratio,
                    isSourceHop: i == canonicalSourceHopIndex,
                    showPhaseHeader,
                    isAlternateRow: (phaseRowIndex & 1) == 1,
                    hopLoc,
                    hopLoc is not null && _sourceNavigation.CanOpen(hopLoc));
                phaseRowIndex++;
            }

            Hops = hopModels;
        }

        IsCopied = false;
        RaiseAllChanged();
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        _copiedResetTimer?.Stop();
        _copiedResetTimer = null;
    }

    private void RaiseAllChanged()
    {
        RaisePropertyChanged(nameof(HasEntry));
        RaisePropertyChanged(nameof(EventTitle));
        RaisePropertyChanged(nameof(CategoryLabel));
        RaisePropertyChanged(nameof(CategoryBrush));
        RaisePropertyChanged(nameof(IsHandled));
        RaisePropertyChanged(nameof(IsUnhandled));
        RaisePropertyChanged(nameof(StatusText));
        RaisePropertyChanged(nameof(DurationText));
        RaisePropertyChanged(nameof(CoalescedSummaryText));
        RaisePropertyChanged(nameof(IsSlow));
        RaisePropertyChanged(nameof(TimestampText));
        RaisePropertyChanged(nameof(RoutesText));
        RaisePropertyChanged(nameof(RoutesToolTip));
        RaisePropertyChanged(nameof(HasRepeat));
        RaisePropertyChanged(nameof(RepeatText));
        RaisePropertyChanged(nameof(HasPayload));
        RaisePropertyChanged(nameof(PayloadSummary));
        RaisePropertyChanged(nameof(SourceDescription));
        RaisePropertyChanged(nameof(SourceToolTip));
        RaisePropertyChanged(nameof(CanLocateSource));
        RaisePropertyChanged(nameof(SourceLocationText));
        RaisePropertyChanged(nameof(HasSourceLocation));
        RaisePropertyChanged(nameof(CanGoToSource));
        RaisePropertyChanged(nameof(HasHandledBy));
        RaisePropertyChanged(nameof(HandledByDescription));
        RaisePropertyChanged(nameof(HandledByToolTip));
        RaisePropertyChanged(nameof(CanLocateHandledBy));
        RaisePropertyChanged(nameof(HandledBySourceLocationText));
        RaisePropertyChanged(nameof(HasHandledBySourceLocation));
        RaisePropertyChanged(nameof(CanGoToHandledBySource));
        RaisePropertyChanged(nameof(WaterfallHeaderText));
        RaisePropertyChanged(nameof(HopCountText));

        LocateSourceCommand.RaiseCanExecuteChanged();
        GoToSourceCommand.RaiseCanExecuteChanged();
        LocateHandledByCommand.RaiseCanExecuteChanged();
        GoToHandledBySourceCommand.RaiseCanExecuteChanged();
        CopyForAiCommand.RaiseCanExecuteChanged();
    }

    private void LocateSource()
    {
        if (_entry?.Source?.TryGetTarget() is { } target)
        {
            _locateTargetAction?.Invoke(target);
        }
    }

    private void GoToSource()
    {
        if (_sourceLocation is not null)
        {
            _sourceNavigation.Open(_sourceLocation);
        }
    }

    private void LocateHandledBy()
    {
        if (_entry?.HandledBy?.TryGetTarget() is { } target)
        {
            _locateTargetAction?.Invoke(target);
        }
    }

    private void GoToHandledBySource()
    {
        if (_handledByLocation is not null)
        {
            _sourceNavigation.Open(_handledByLocation);
        }
    }

    private void LocateHop(EventHopViewModel? hop)
    {
        if (hop?.TargetRef.TryGetTarget() is { } target)
        {
            _locateTargetAction?.Invoke(target);
        }
    }

    private void GoToHopSource(EventHopViewModel? hop)
    {
        if (hop?.SourceLocation is { } location)
        {
            _sourceNavigation.Open(location);
        }
    }

    private void CopyForAi()
    {
        if (_entry is null || _clipboardProvider() is not { } clipboard)
        {
            return;
        }

        var markdown = EventTraceExporter.ExportSingleEventForAi(_entry, _sourceLocator);
        clipboard.SetTextAsync(markdown).Detach("Failed to copy event trace.");

        IsCopied = true;
        if (_copiedResetTimer is null)
        {
            _copiedResetTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            _copiedResetTimer.Tick += (_, _) =>
            {
                _copiedResetTimer?.Stop();
                IsCopied = false;
            };
        }

        _copiedResetTimer.Stop();
        _copiedResetTimer.Start();
    }
}
