using System.Windows.Input;
using Avalonia.Rendering;
using ClassicDiagnostics.Avalonia.Common;
using ClassicDiagnostics.Avalonia.Controls;
using ClassicDiagnostics.Avalonia.Services;
using ClassicDiagnostics.Avalonia.Views.Elements;

namespace ClassicDiagnostics.Avalonia.Views;

internal sealed class DevToolsShellViewModel : ObservableObject, IDisposable
{
    private readonly DevToolsSession _session;
    private readonly CompositeDisposable _subscriptions = new();
    private DevToolsViewKind _selectedViewKind;
    private bool _showImplementedInterfaces;
    private bool _isDarkTheme;
    private bool _isDisposed;

    public DevToolsShellViewModel(DevToolsSession session, DevToolsWindow window)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        Window = window ?? throw new ArgumentNullException(nameof(window));

        _showImplementedInterfaces = session.Options.ShowImplementedInterfaces;
        _selectedViewKind = session.Options.LaunchView;
        _isDarkTheme = window.ActualThemeVariant == ThemeVariant.Dark;

        Elements = new ElementsViewModel(session);

        Tabs =
        [
            new NavTabItem(DevToolsViewKind.Elements, "Elements", DevIconKind.Elements, SelectView),
            new NavTabItem(DevToolsViewKind.Changes, "Changes", DevIconKind.Changes, SelectView),
            new NavTabItem(DevToolsViewKind.Events, "Events", DevIconKind.Events, SelectView),
            new NavTabItem(DevToolsViewKind.Trace, "Trace", DevIconKind.Trace, SelectView),
            new NavTabItem(DevToolsViewKind.HotKeys, "HotKeys", DevIconKind.HotKeys, SelectView),
            new NavTabItem(DevToolsViewKind.Settings, "Settings", DevIconKind.Settings, SelectView),
        ];

        SpeedPresets =
        [
            new SpeedPresetItem(0.1, "0.1x", SelectSpeed),
            new SpeedPresetItem(0.25, "0.25x", SelectSpeed),
            new SpeedPresetItem(0.5, "0.5x", SelectSpeed),
            new SpeedPresetItem(1.0, "1x", SelectSpeed),
            new SpeedPresetItem(2.0, "2x", SelectSpeed),
            new SpeedPresetItem(5.0, "5x", SelectSpeed),
        ];

        var hotKeys = session.Options.HotKeys;
        HotKeyItems =
        [
            new HotKeyItem(session.Options.Gesture.ToString(), "Open / Activate DevTools", "Opens the singleton DevTools window."),
            new HotKeyItem(
                hotKeys.InspectHoveredControl.ToString(),
                "Inspect Control Under Pointer",
                "Selects the visual currently under the host pointer."),
            new HotKeyItem(
                hotKeys.TogglePopupFreeze.ToString(),
                "Toggle Popup Freeze",
                "Prevents host popups from closing on light-dismiss or focus loss."),
            new HotKeyItem(
                hotKeys.ToggleTimeFreeze.ToString(),
                "Toggle Animation Clock Freeze",
                "Freezes or resumes global Avalonia animation and transition clocks."),
            new HotKeyItem(hotKeys.ValueFramesFreeze.ToString(), "Freeze Value Frames", "Pauses live updates for style value frames."),
            new HotKeyItem(hotKeys.ValueFramesUnfreeze.ToString(), "Resume Value Frames", "Resumes live updates for style value frames."),
            new HotKeyItem(
                hotKeys.ScreenshotSelectedControl.ToString(),
                "Screenshot Selected Control",
                "Captures a PNG screenshot of the currently selected control."),
        ];

        ToggleTimeFreezeCommand = new RelayCommand(() => Clock.ToggleFreeze());
        StepFrameCommand = new RelayCommand(() => Clock.Step(TimeSpan.FromMilliseconds(16.6667)));
        ResetClockCommand = new RelayCommand(() => Clock.Reset());
        ToggleThemeCommand = new RelayCommand(ToggleTheme);

        Clock.PropertyChanged += OnClockPropertyChanged;
        Window.ActualThemeVariantChanged += OnWindowActualThemeChanged;

        _subscriptions.Add(new ActionDisposable(() => Clock.PropertyChanged -= OnClockPropertyChanged));
        _subscriptions.Add(new ActionDisposable(() => Window.ActualThemeVariantChanged -= OnWindowActualThemeChanged));

        SelectView(_selectedViewKind);
        UpdateSpeedSelection();
    }

    public DevToolsWindow Window { get; }

    public ElementsViewModel Elements { get; }

    public ControllableClockService Clock => _session.ClockService;

    public PopupFreezeService PopupFreeze => _session.PopupFreezeService;

    public ElementPickerService Picker => _session.PickerService;

    public DevToolsRootRegistry RootRegistry => _session.RootRegistry;

    public IReadOnlyList<NavTabItem> Tabs { get; }

    public IReadOnlyList<SpeedPresetItem> SpeedPresets { get; }

    public IReadOnlyList<HotKeyItem> HotKeyItems { get; }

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
                RaisePropertyChanged(nameof(IsTraceView));
                RaisePropertyChanged(nameof(IsHotKeysView));
                RaisePropertyChanged(nameof(IsSettingsView));
            }
        }
    }

    public bool IsElementsView => SelectedViewKind == DevToolsViewKind.Elements;

    public bool IsChangesView => SelectedViewKind == DevToolsViewKind.Changes;

    public bool IsEventsView => SelectedViewKind == DevToolsViewKind.Events;

    public bool IsTraceView => SelectedViewKind == DevToolsViewKind.Trace;

    public bool IsHotKeysView => SelectedViewKind == DevToolsViewKind.HotKeys;

    public bool IsSettingsView => SelectedViewKind == DevToolsViewKind.Settings;

    public bool IsDarkTheme
    {
        get => _isDarkTheme;
        set
        {
            if (SetProperty(ref _isDarkTheme, value))
            {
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

    public bool ShowImplementedInterfaces
    {
        get => _showImplementedInterfaces;
        set
        {
            if (SetProperty(ref _showImplementedInterfaces, value))
            {
                _session.Options.ShowImplementedInterfaces = value;
                Elements.RefreshImplementedInterfacesVisibility();
            }
        }
    }

    public bool ShowFpsOverlay
    {
        get => GetDebugOverlay(RendererDebugOverlays.Fps);
        set => SetDebugOverlay(RendererDebugOverlays.Fps, value);
    }

    public bool ShowDirtyRectsOverlay
    {
        get => GetDebugOverlay(RendererDebugOverlays.DirtyRects);
        set => SetDebugOverlay(RendererDebugOverlays.DirtyRects, value);
    }

    public bool ShowLayoutTimeGraphOverlay
    {
        get => GetDebugOverlay(RendererDebugOverlays.LayoutTimeGraph);
        set => SetDebugOverlay(RendererDebugOverlays.LayoutTimeGraph, value);
    }

    public bool ShowRenderTimeGraphOverlay
    {
        get => GetDebugOverlay(RendererDebugOverlays.RenderTimeGraph);
        set => SetDebugOverlay(RendererDebugOverlays.RenderTimeGraph, value);
    }

    public ICommand ToggleTimeFreezeCommand { get; }

    public ICommand StepFrameCommand { get; }

    public ICommand ResetClockCommand { get; }

    public ICommand ToggleThemeCommand { get; }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        Elements.Dispose();
        _subscriptions.Dispose();
    }

    private void SelectView(DevToolsViewKind kind)
    {
        SelectedViewKind = kind;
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

    private bool GetDebugOverlay(RendererDebugOverlays overlay)
    {
        var roots = RootRegistry.HostTopLevels;
        return roots.Count > 0 && (roots[0].RendererDiagnostics.DebugOverlays & overlay) != 0;
    }

    private void SetDebugOverlay(RendererDebugOverlays overlay, bool enabled)
    {
        foreach (var topLevel in RootRegistry.HostTopLevels)
        {
            var current = topLevel.RendererDiagnostics.DebugOverlays;
            topLevel.RendererDiagnostics.DebugOverlays = enabled ? current | overlay : current & ~overlay;
        }

        RaisePropertyChanged(nameof(ShowFpsOverlay));
        RaisePropertyChanged(nameof(ShowDirtyRectsOverlay));
        RaisePropertyChanged(nameof(ShowLayoutTimeGraphOverlay));
        RaisePropertyChanged(nameof(ShowRenderTimeGraphOverlay));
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