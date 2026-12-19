using Avalonia.VisualTree;
using ClassicDiagnostics.Avalonia.Internals;
using ClassicDiagnostics.Avalonia.Services;
using ClassicDiagnostics.Avalonia.Views.Elements;
using ClassicDiagnostics.Avalonia.Views.Elements.Properties;

namespace ClassicDiagnostics.Avalonia.Views;

internal partial class DevToolsWindow : Window, IDevToolsRoot, IStyleHost
{
    public DevToolsWindow(DevToolsSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        // Pin DevTools onto the real global clock before loading UI or starting animations
        // so freezing or scaling host animation clocks never affects DevTools itself.
        AvaloniaInternals.SetAnimatableClock(this, session.ClockService.RealClock);

        InitializeComponent();

        if (Theme is null && this.FindResource(typeof(Window)) is ControlTheme windowTheme)
        {
            Theme = windowTheme;
        }

        ViewModel = new DevToolsShellViewModel(session, this);
        DataContext = ViewModel;

        if (session.Options.StartupScreenIndex is { } screenIndex)
        {
            EventHandler? handleOpened = null;
            handleOpened = (_, _) =>
            {
                Opened -= handleOpened;
                var screens = Screens;
                if (screenIndex >= 0 && screenIndex < screens.ScreenCount)
                {
                    Position = screens.All[screenIndex].Bounds.TopLeft;
                    WindowState = WindowState.Maximized;
                }
            };
            Opened += handleOpened;
        }
    }

    public DevToolsShellViewModel ViewModel { get; }

    IStyleHost? IStyleHost.StylingParent => null;

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        if (e.Handled || e.Key != Key.F || !e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            return;
        }

        if (!ViewModel.IsElementsView)
        {
            return;
        }

        var isInProperties = (e.Source as Visual)?.GetSelfAndVisualAncestors().OfType<PropertiesView>().Any() == true;
        if (isInProperties)
        {
            return;
        }

        if (this.GetVisualDescendants().OfType<ElementsView>().FirstOrDefault() is { } elementsView)
        {
            elementsView.OpenAndFocusSearch();
            e.Handled = true;
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        ViewModel.Dispose();
    }
}