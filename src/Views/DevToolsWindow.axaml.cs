using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Internals;
using OpenDevTools.Avalonia.Services;
using OpenDevTools.Avalonia.Views.Changes;
using OpenDevTools.Avalonia.Views.Console;
using OpenDevTools.Avalonia.Views.Elements;
using OpenDevTools.Avalonia.Views.Elements.Properties;
using OpenDevTools.Avalonia.Views.Events;

namespace OpenDevTools.Avalonia.Views;

internal partial class DevToolsWindow : Window, IDevToolsRoot, IStyleHost
{
    private readonly DevToolsSession _session;
    private EventHandler? _openedHandler;
    private bool _isWindowOpened;

    public DevToolsWindow(DevToolsSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        _session = session;

        // Pin DevTools onto the real global clock before loading UI or starting animations
        // so freezing or scaling host animation clocks never affects DevTools itself.
        AvaloniaInternals.SetAnimatableClock(this, session.ClockService.RealClock);

        using (AvaloniaInternals.SuppressDevToolsLogs())
        {
            InitializeComponent();
            AvaloniaInternals.MarkDevToolsSubtree(this);

            ToolTipService = new MorphingToolTipService(this, PART_ToolTipHost, session.ClockService.RealClock);

            if (Theme is null && this.FindResource(typeof(Window)) is ControlTheme windowTheme)
            {
                Theme = windowTheme;
            }

            ViewModel = new DevToolsShellViewModel(session, this);
            DataContext = ViewModel;
        }

        AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(KeyUpEvent, OnWindowKeyUp, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerMovedEvent, OnWindowPointerActivity, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerPressedEvent, OnWindowPointerActivity, RoutingStrategies.Tunnel, handledEventsToo: true);
        Deactivated += OnWindowDeactivated;

        _openedHandler = (_, _) =>
        {
            if (_openedHandler is not null)
            {
                Opened -= _openedHandler;
                _openedHandler = null;
            }
            if (session.Options.StartupScreenIndex is { } screenIndex)
            {
                var screens = Screens;
                if (screenIndex >= 0 && screenIndex < screens.ScreenCount)
                {
                    var screen = screens.All[screenIndex];
                    var workingArea = screen.WorkingArea.Width > 0 && screen.WorkingArea.Height > 0
                        ? screen.WorkingArea
                        : screen.Bounds;
                    var scaling = screen.Scaling > 0 ? screen.Scaling : 1.0;
                    var maxDipWidth = workingArea.Width / scaling;
                    var maxDipHeight = workingArea.Height / scaling;
                    if (Width > maxDipWidth)
                    {
                        Width = maxDipWidth;
                    }

                    if (Height > maxDipHeight)
                    {
                        Height = maxDipHeight;
                    }

                    Position = ComputeStartupPosition(workingArea, new Size(Width, Height), scaling);
                }
            }

            if (session.Settings.WindowMaximized)
            {
                WindowState = WindowState.Maximized;
            }

            _isWindowOpened = true;
        };
        Opened += _openedHandler;
        Resized += OnWindowResized;
        PropertyChanged += OnWindowPropertyChanged;
    }

    internal static PixelPoint ComputeStartupPosition(PixelRect workingArea, Size windowDipSize, double scaling)
    {
        if (workingArea.Width <= 0 ||
            workingArea.Height <= 0 ||
            !double.IsFinite(windowDipSize.Width) ||
            !double.IsFinite(windowDipSize.Height) ||
            windowDipSize.Width <= 0 ||
            windowDipSize.Height <= 0)
        {
            return workingArea.TopLeft;
        }

        var effectiveScaling = double.IsFinite(scaling) && scaling > 0 ? scaling : 1.0;
        var scaledWidth = windowDipSize.Width * effectiveScaling;
        var scaledHeight = windowDipSize.Height * effectiveScaling;
        var pixelWidth = scaledWidth >= workingArea.Width ? workingArea.Width : (int)Math.Round(scaledWidth);
        var pixelHeight = scaledHeight >= workingArea.Height ? workingArea.Height : (int)Math.Round(scaledHeight);
        var x = workingArea.X + Math.Max(0, (workingArea.Width - pixelWidth) / 2);
        var y = workingArea.Y + Math.Max(0, (workingArea.Height - pixelHeight) / 2);
        return new PixelPoint(x, y);
    }

    public DevToolsShellViewModel ViewModel { get; }

    internal DevToolsSession Session => _session;

    internal MorphingToolTipService ToolTipService { get; }

    IStyleHost? IStyleHost.StylingParent => null;

    protected override Size MeasureOverride(Size availableSize)
    {
        using var _ = AvaloniaInternals.SuppressDevToolsLogs();
        return base.MeasureOverride(availableSize);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        using var _ = AvaloniaInternals.SuppressDevToolsLogs();
        return base.ArrangeOverride(finalSize);
    }

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        AvaloniaInternals.MarkDevToolsSubtree(this);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        if (e.Handled || e.Key != Key.F || !e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            return;
        }

        if (ViewModel.IsConsoleView)
        {
            if (this.GetVisualDescendants().OfType<ConsoleView>().FirstOrDefault() is { } consoleView)
            {
                consoleView.OpenAndFocusFind();
                e.Handled = true;
            }

            return;
        }

        if (ViewModel.IsChangesView)
        {
            if (this.GetVisualDescendants().OfType<ChangesView>().FirstOrDefault() is { } changesView)
            {
                changesView.FocusFilterBox();
                e.Handled = true;
            }

            return;
        }

        if (ViewModel.IsEventsView)
        {
            if (this.GetVisualDescendants().OfType<EventsView>().FirstOrDefault() is { } eventsView)
            {
                eventsView.FocusFilterBox();
                e.Handled = true;
            }

            return;
        }

        if (!ViewModel.IsElementsView)
        {
            return;
        }

        if (e.Source is Visual sourceVisual)
        {
            foreach (var ancestor in sourceVisual.GetSelfAndVisualAncestors())
            {
                switch (ancestor)
                {
                    case PropertiesView:
                        return;
                    case StylesView stylesView:
                        stylesView.FocusFilterBox();
                        e.Handled = true;
                        return;
                    case ElementResourcesView resourcesView:
                        resourcesView.FocusFilterBox();
                        e.Handled = true;
                        return;
                    case ElementEventsView elementEventsView:
                        elementEventsView.FocusFilterBox();
                        e.Handled = true;
                        return;
                }
            }
        }

        if (this.GetVisualDescendants().OfType<ElementsView>().FirstOrDefault() is { } elementsView)
        {
            elementsView.OpenAndFocusSearch();
            e.Handled = true;
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        if (_openedHandler is not null)
        {
            Opened -= _openedHandler;
            _openedHandler = null;
        }

        Deactivated -= OnWindowDeactivated;
        Resized -= OnWindowResized;
        PropertyChanged -= OnWindowPropertyChanged;
        _session.RefreshHold.SetHeld(false);
        _session.DetachedInspectors.CloseAll();
        ToolTipService.Dispose();
        _session.Settings.FlushPendingSave();
        base.OnClosed(e);
        ViewModel.Dispose();
    }

    private void OnWindowDeactivated(object? sender, EventArgs e)
    {
        _session.RefreshHold.SetHeld(false);
    }

    private void OnWindowResized(object? sender, WindowResizedEventArgs e)
    {
        if (!_isWindowOpened || WindowState != WindowState.Normal)
        {
            return;
        }

        var size = ClientSize.Width > 0 && ClientSize.Height > 0 ? ClientSize : Bounds.Size;
        if (size.Width >= DevToolsColumnDefaults.MinWindowWidth &&
            size.Height >= DevToolsColumnDefaults.MinWindowHeight &&
            double.IsFinite(size.Width) &&
            double.IsFinite(size.Height))
        {
            _session.Settings.WindowWidth = size.Width;
            _session.Settings.WindowHeight = size.Height;
        }
    }

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (!_isWindowOpened || e.Property != WindowStateProperty)
        {
            return;
        }

        if (WindowState is WindowState.Normal or WindowState.Maximized)
        {
            _session.Settings.WindowMaximized = WindowState == WindowState.Maximized;
        }
    }

    private static bool IsPureControlModifiers(KeyModifiers modifiers) =>
        (modifiers & (KeyModifiers.Control | KeyModifiers.Shift | KeyModifiers.Alt | KeyModifiers.Meta)) == KeyModifiers.Control;

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key is Key.LeftCtrl or Key.RightCtrl)
        {
            var effective = e.KeyModifiers | KeyModifiers.Control;
            _session.RefreshHold.SetHeld(IsPureControlModifiers(effective));
        }
        else if (e.Key is Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin)
        {
            _session.RefreshHold.SetHeld(false);
        }
    }

    private void OnWindowKeyUp(object? sender, KeyEventArgs e)
    {
        if (e.Key is Key.LeftCtrl or Key.RightCtrl || !e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            _session.RefreshHold.SetHeld(false);
        }
    }

    private void OnWindowPointerActivity(object? sender, PointerEventArgs e)
    {
        if (_session.RefreshHold.IsHeld && !IsPureControlModifiers(e.KeyModifiers))
        {
            _session.RefreshHold.SetHeld(false);
        }
    }
}
