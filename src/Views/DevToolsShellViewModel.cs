using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Services;
using OpenDevTools.Avalonia.Services.Console;
using OpenDevTools.Avalonia.Views.Changes;
using OpenDevTools.Avalonia.Views.Console;
using OpenDevTools.Avalonia.Views.Elements;
using OpenDevTools.Avalonia.Views.Events;
using OpenDevTools.Avalonia.Views.Settings;

namespace OpenDevTools.Avalonia.Views;

internal sealed class DevToolsShellViewModel : ObservableObject, IDisposable
{
    private readonly DevToolsSession _session;
    private readonly CompositeDisposable _subscriptions = new();
    private readonly Dictionary<DevToolsViewKind, ActivatableViewModel> _activatableViews;
    private readonly string _inspectGestureText;
    private DevToolsViewKind _selectedViewKind;
    private bool _isDarkTheme;
    private bool _isDisposed;

    public DevToolsShellViewModel(DevToolsSession session, DevToolsWindow window)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        Window = window ?? throw new ArgumentNullException(nameof(window));

        _selectedViewKind = Enum.IsDefined(session.Options.LaunchView)
            ? session.Options.LaunchView
            : DevToolsViewKind.Elements;

        Elements = new ElementsViewModel(session, OpenTargetInGlobalEvents, () => window.Clipboard);
        Changes = new ChangesViewModel(session, () => window.Clipboard, NavigateToElementAndProperty);
        Events = new EventsViewModel(session, () => window.Clipboard, NavigateToElement);
        Console = new ConsoleViewModel(session, () => window.Clipboard, NavigateToElement);
        Settings = new SettingsViewModel(session, () => window.Clipboard);

        _activatableViews = new Dictionary<DevToolsViewKind, ActivatableViewModel>
        {
            [DevToolsViewKind.Elements] = Elements,
            [DevToolsViewKind.Changes] = Changes,
            [DevToolsViewKind.Events] = Events,
            [DevToolsViewKind.Console] = Console,
        };

        var changesTab = new NavTabItem(DevToolsViewKind.Changes, "Changes", DevIconKind.Changes, SelectView)
        {
            BadgeCount = _session.ChangeLedger.PendingCount,
        };
        var consoleTab = new NavTabItem(DevToolsViewKind.Console, "Console", DevIconKind.Console, SelectView)
        {
            IsDangerBadge = true,
        };

        Tabs =
        [
            new NavTabItem(DevToolsViewKind.Elements, "Elements", DevIconKind.Elements, SelectView),
            changesTab,
            new NavTabItem(DevToolsViewKind.Events, "Events", DevIconKind.Events, SelectView),
            consoleTab,
            new NavTabItem(DevToolsViewKind.HotKeys, "HotKeys", DevIconKind.HotKeys, SelectView),
            new NavTabItem(DevToolsViewKind.Settings, "Settings", DevIconKind.Settings, SelectView),
        ];

        _session.ChangeLedger.EntriesChanged += OnChangeLedgerEntriesChanged;
        _subscriptions.Add(Disposable.Create(() => _session.ChangeLedger.EntriesChanged -= OnChangeLedgerEntriesChanged));

        _session.LogCollector.LogsChanged += OnConsoleLogsChanged;
        _subscriptions.Add(Disposable.Create(() => _session.LogCollector.LogsChanged -= OnConsoleLogsChanged));

        SpeedPresets =
        [
            new SpeedPresetItem(0.1, "0.1x", SelectSpeed),
            new SpeedPresetItem(0.25, "0.25x", SelectSpeed),
            new SpeedPresetItem(0.5, "0.5x", SelectSpeed),
            new SpeedPresetItem(1.0, "1x", SelectSpeed),
            new SpeedPresetItem(2.0, "2x", SelectSpeed),
            new SpeedPresetItem(5.0, "5x", SelectSpeed),
        ];

        var hotKeys = session.Options.HotKeys ?? new HotKeyConfiguration();
        _inspectGestureText = FormatKeyGesture(hotKeys.InspectHoveredControl);
        HotKeyItems =
        [
            new HotKeyItem(FormatKeyGesture(session.Options.Gesture), "Open / Activate DevTools", "Opens the singleton DevTools window."),
            new HotKeyItem(
                _inspectGestureText,
                "Inspect Control Under Pointer",
                "Selects the visual currently under the host pointer."),
            new HotKeyItem(
                "Alt (while picking)",
                "Include Hit-Test-Off Visuals",
                "Hold Alt in Pick Mode to hit-test visuals with IsHitTestVisible=false."),
            new HotKeyItem(
                FormatKeyGesture(hotKeys.TogglePopupFreeze),
                "Toggle Popup Freeze",
                "Prevents host popups from closing on light-dismiss or focus loss."),
            new HotKeyItem(
                FormatKeyGesture(hotKeys.ToggleTimeFreeze),
                "Toggle Animation Clock Freeze",
                "Freezes or resumes global Avalonia animation and transition clocks."),
            new HotKeyItem(FormatKeyGesture(hotKeys.ValueFramesFreeze), "Freeze Value Frames", "Pauses live updates for style value frames."),
            new HotKeyItem(FormatKeyGesture(hotKeys.ValueFramesUnfreeze), "Resume Value Frames", "Resumes live updates for style value frames."),
            new HotKeyItem(
                FormatKeyGesture(hotKeys.ScreenshotSelectedControl),
                "Screenshot Selected Control",
                "Captures a PNG screenshot of the currently selected control."),
            new HotKeyItem(
                "Ctrl+F",
                "Search / Find",
                "Opens search in Elements or context-preserving Find in Console."),
            new HotKeyItem(
                "Hold Ctrl",
                "Pause Live Refresh",
                "Temporarily pauses live updates in Events, Console, Properties, Styles, Layout, and Tree while held."),
        ];

        ToggleTimeFreezeCommand = new RelayCommand(() => Clock.ToggleFreeze());
        StepFrameCommand = new RelayCommand(() => Clock.Step(TimeSpan.FromMilliseconds(16.6667)));
        ResetClockCommand = new RelayCommand(() => Clock.Reset());
        ToggleThemeCommand = new RelayCommand(ToggleTheme);
        DismissBannerCommand = new RelayCommand(() => _session.Settings.IsAccelerateBannerDismissed = true);

        Clock.PropertyChanged += OnClockPropertyChanged;
        Window.ActualThemeVariantChanged += OnWindowActualThemeChanged;

        _subscriptions.Add(Disposable.Create(() => Clock.PropertyChanged -= OnClockPropertyChanged));
        _subscriptions.Add(Disposable.Create(() => Window.ActualThemeVariantChanged -= OnWindowActualThemeChanged));
        _subscriptions.SubscribePropertyChanged(_session.Settings, OnSettingsPropertyChanged);
        _subscriptions.SubscribePropertyChanged(Picker, OnPickerPropertyChanged);

        ApplyThemePreference();
        ApplyLayoutClasses();
        _isDarkTheme = window.ActualThemeVariant == ThemeVariant.Dark;

        SelectView(_selectedViewKind);
        UpdateSpeedSelection();
    }

    public DevToolsWindow Window { get; }

    public ElementsViewModel Elements { get; }

    public ChangesViewModel Changes { get; }

    public EventsViewModel Events { get; }

    public ConsoleViewModel Console { get; }

    public SettingsViewModel Settings { get; }

    public ControllableClockService Clock => _session.ClockService;

    public PopupFreezeService PopupFreeze => _session.PopupFreezeService;

    public LiveRefreshHoldService RefreshHold => _session.RefreshHold;

    public DevToolsToastService Toasts => _session.ToastService;

    public ElementPickerService Picker => _session.PickerService;

    public DevToolsRootRegistry RootRegistry => _session.RootRegistry;

    public IReadOnlyList<NavTabItem> Tabs { get; }

    public IReadOnlyList<SpeedPresetItem> SpeedPresets { get; }

    public IReadOnlyList<HotKeyItem> HotKeyItems { get; }

    public string InspectHintText => Picker.IsPicking
        ? "Pick mode: Click to select, Wheel to cycle depth, Hold Alt for hit-test-off, Esc to cancel."
        : $"Press {_inspectGestureText} over a control to inspect.";

    private static string FormatKeyGesture(KeyGesture? gesture)
    {
        if (gesture is null)
        {
            return "None";
        }

        if (gesture.Key != Key.None)
        {
            return gesture.ToString();
        }

        var parts = new List<string>(4);
        if (gesture.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            parts.Add("Ctrl");
        }

        if (gesture.KeyModifiers.HasFlag(KeyModifiers.Alt))
        {
            parts.Add("Alt");
        }

        if (gesture.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            parts.Add("Shift");
        }

        if (gesture.KeyModifiers.HasFlag(KeyModifiers.Meta))
        {
            parts.Add("Meta");
        }

        return parts.Count > 0 ? string.Join('+', parts) : "None";
    }

    public DevToolsViewKind SelectedViewKind
    {
        get => _selectedViewKind;
        private set
        {
            if (SetProperty(ref _selectedViewKind, value))
            {
                RaisePropertyChanged(nameof(IsElementsView));
                RaisePropertyChanged(nameof(IsChangesView));
                RaisePropertyChanged(nameof(IsEventsView));
                RaisePropertyChanged(nameof(IsConsoleView));
                RaisePropertyChanged(nameof(IsHotKeysView));
                RaisePropertyChanged(nameof(IsSettingsView));
            }
        }
    }

    public bool IsElementsView => SelectedViewKind == DevToolsViewKind.Elements;

    public bool IsChangesView => SelectedViewKind == DevToolsViewKind.Changes;

    public bool IsEventsView => SelectedViewKind == DevToolsViewKind.Events;

    public bool IsConsoleView => SelectedViewKind == DevToolsViewKind.Console;

    public bool IsHotKeysView => SelectedViewKind == DevToolsViewKind.HotKeys;

    public bool IsSettingsView => SelectedViewKind == DevToolsViewKind.Settings;

    public bool IsDarkTheme
    {
        get => _isDarkTheme;
        set
        {
            if (SetProperty(ref _isDarkTheme, value))
            {
                _session.Settings.Theme = value ? DevToolsThemePreference.Dark : DevToolsThemePreference.Light;
                Window.RequestedThemeVariant = value ? ThemeVariant.Dark : ThemeVariant.Light;
                RaisePropertyChanged(nameof(ThemeButtonLabel));
                RaisePropertyChanged(nameof(ThemeIconKind));
            }
        }
    }

    public string ThemeButtonLabel => _isDarkTheme ? "Dark" : "Light";

    public DevIconKind ThemeIconKind => _isDarkTheme ? DevIconKind.Moon : DevIconKind.Sun;

    public string TimeFreezeButtonLabel => Clock.IsFrozen ? "Resume" : "Freeze";

    public DevIconKind TimeFreezeIconKind => Clock.IsFrozen ? DevIconKind.Play : DevIconKind.Pause;

    public string ClockChipLabel => Clock.IsFrozen ? "Frozen" : $"{Clock.SpeedScale:0.##}x";

    public SpeedPresetItem? SelectedSpeedPreset
    {
        get => SpeedPresets.FirstOrDefault(p => p.IsSelected);
        set
        {
            if (value is not null && Math.Abs(Clock.SpeedScale - value.Scale) >= 0.001)
            {
                SelectSpeed(value.Scale);
            }
        }
    }

    public ICommand ToggleTimeFreezeCommand { get; }

    public ICommand StepFrameCommand { get; }

    public ICommand ResetClockCommand { get; }

    public bool IsBannerVisible => !_session.Settings.IsAccelerateBannerDismissed;

    public ICommand ToggleThemeCommand { get; }

    public ICommand DismissBannerCommand { get; }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        foreach (var view in _activatableViews.Values)
        {
            view.IsViewActive = false;
        }

        Elements.Dispose();
        Changes.Dispose();
        Events.Dispose();
        Console.Dispose();
        Settings.Dispose();
        _subscriptions.Dispose();
    }

    private void NavigateToElement(object target)
    {
        SelectView(DevToolsViewKind.Elements);
        Elements.SelectTarget(target);
    }

    private void NavigateToElementAndProperty(object target, AvaloniaProperty? property)
    {
        SelectView(DevToolsViewKind.Elements);
        Elements.NavigateToElementAndProperty(target, property);
    }

    private void OpenTargetInGlobalEvents(object target)
    {
        SelectView(DevToolsViewKind.Events);
        Events.FilterByTarget(target);
    }

    public void SelectView(DevToolsViewKind kind)
    {
        if (!Enum.IsDefined(kind))
        {
            kind = DevToolsViewKind.Elements;
        }

        SelectedViewKind = kind;
        if (kind == DevToolsViewKind.Console)
        {
            var consoleTab = Tabs.FirstOrDefault(static tab => tab.Kind == DevToolsViewKind.Console);
            if (consoleTab is not null)
            {
                consoleTab.BadgeCount = 0;
            }
        }

        foreach (var (viewKind, view) in _activatableViews)
        {
            view.IsViewActive = viewKind == kind;
        }

        foreach (var tab in Tabs)
        {
            tab.IsSelected = tab.Kind == kind;
        }
    }

    private void SelectSpeed(double scale)
    {
        Clock.SetSpeedScale(scale);
        UpdateSpeedSelection();
    }

    private void UpdateSpeedSelection()
    {
        foreach (var preset in SpeedPresets)
        {
            preset.IsSelected = Math.Abs(Clock.SpeedScale - preset.Scale) < 0.001;
        }
    }

    private void ToggleTheme()
    {
        IsDarkTheme = !IsDarkTheme;
    }

    private void ApplyThemePreference()
    {
        Window.RequestedThemeVariant = _session.Settings.Theme switch
        {
            DevToolsThemePreference.Light => ThemeVariant.Light,
            DevToolsThemePreference.Dark => ThemeVariant.Dark,
            _ => ThemeVariant.Default,
        };
    }

    private void ApplyLayoutClasses()
    {
        Window.Classes.Set("comfortable", _session.Settings.Density == DevToolsDensity.Comfortable);
        Window.Classes.Set("large", _session.Settings.Density == DevToolsDensity.Large);
        Window.Classes.Set("zebra-rows", _session.Settings.AlternatingPropertyRows);
    }

    private void OnSettingsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(DevToolsSettingsService.Theme):
                ApplyThemePreference();
                break;
            case nameof(DevToolsSettingsService.Density):
            case nameof(DevToolsSettingsService.AlternatingPropertyRows):
                ApplyLayoutClasses();
                break;
            case nameof(DevToolsSettingsService.IsAccelerateBannerDismissed):
                RaisePropertyChanged(nameof(IsBannerVisible));
                break;
        }
    }

    private void OnPickerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ElementPickerService.IsPicking))
        {
            RaisePropertyChanged(nameof(InspectHintText));
        }
    }

    private void OnClockPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ControllableClockService.IsFrozen):
                RaisePropertyChanged(nameof(TimeFreezeButtonLabel));
                RaisePropertyChanged(nameof(TimeFreezeIconKind));
                RaisePropertyChanged(nameof(ClockChipLabel));
                break;
            case nameof(ControllableClockService.SpeedScale):
                UpdateSpeedSelection();
                RaisePropertyChanged(nameof(ClockChipLabel));
                RaisePropertyChanged(nameof(SelectedSpeedPreset));
                break;
        }
    }

    private void OnChangeLedgerEntriesChanged(object? sender, EventArgs e)
    {
        if (_isDisposed)
        {
            return;
        }

        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(UpdateChangesBadgeCount);
            return;
        }

        UpdateChangesBadgeCount();
    }

    private void UpdateChangesBadgeCount()
    {
        if (_isDisposed)
        {
            return;
        }

        var changesTab = Tabs.FirstOrDefault(static tab => tab.Kind == DevToolsViewKind.Changes);
        if (changesTab is not null)
        {
            changesTab.BadgeCount = _session.ChangeLedger.PendingCount;
        }
    }

    private void OnConsoleLogsChanged(ConsoleLogChangeKind kind, DevToolsLogRecord? record)
    {
        if (_isDisposed)
        {
            return;
        }

        if (kind == ConsoleLogChangeKind.Cleared)
        {
            UpdateConsoleUnreadBadge(reset: true);
            return;
        }

        if (kind == ConsoleLogChangeKind.Added &&
            record is { Level: DevToolsLogLevel.Error or DevToolsLogLevel.Fatal } &&
            SelectedViewKind != DevToolsViewKind.Console)
        {
            UpdateConsoleUnreadBadge(reset: false);
        }
    }

    private void UpdateConsoleUnreadBadge(bool reset)
    {
        if (_isDisposed)
        {
            return;
        }

        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => UpdateConsoleUnreadBadge(reset));
            return;
        }

        if (_isDisposed)
        {
            return;
        }

        var consoleTab = Tabs.FirstOrDefault(static tab => tab.Kind == DevToolsViewKind.Console);
        if (consoleTab is null)
        {
            return;
        }

        if (reset)
        {
            consoleTab.BadgeCount = 0;
        }
        else if (SelectedViewKind != DevToolsViewKind.Console)
        {
            consoleTab.BadgeCount++;
        }
    }

    private void OnWindowActualThemeChanged(object? sender, EventArgs e)
    {
        _isDarkTheme = Window.ActualThemeVariant == ThemeVariant.Dark;
        RaisePropertyChanged(nameof(IsDarkTheme));
        RaisePropertyChanged(nameof(ThemeButtonLabel));
        RaisePropertyChanged(nameof(ThemeIconKind));
    }

    internal sealed class NavTabItem : ObservableObject, IOverflowTabItem
    {
        public NavTabItem(DevToolsViewKind kind, string title, DevIconKind iconKind, Action<DevToolsViewKind> selectAction)
        {
            Kind = kind;
            Title = title;
            IconKind = iconKind;
            SelectCommand = new RelayCommand(() => selectAction(Kind));
        }

        public DevToolsViewKind Kind { get; }

        public string Title { get; }

        public DevIconKind IconKind { get; }

        public bool IsSelected
        {
            get;
            set => SetProperty(ref field, value);
        }

        public int BadgeCount
        {
            get;
            set => SetProperty(ref field, value);
        }

        public bool IsDangerBadge
        {
            get;
            set => SetProperty(ref field, value);
        }

        public ICommand SelectCommand { get; }
    }

    internal sealed class SpeedPresetItem : ObservableObject
    {
        public SpeedPresetItem(double scale, string label, Action<double> selectAction)
        {
            Scale = scale;
            Label = label;
            SelectCommand = new RelayCommand(() => selectAction(Scale));
        }

        public double Scale { get; }

        public string Label { get; }

        public bool IsSelected
        {
            get;
            set => SetProperty(ref field, value);
        }

        public ICommand SelectCommand { get; }
    }

    internal sealed record HotKeyItem(string Gesture, string Name, string Description);
}