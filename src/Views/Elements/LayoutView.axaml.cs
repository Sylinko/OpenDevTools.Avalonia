using Avalonia.Interactivity;
using Avalonia.VisualTree;
using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Inspection.Styles;

namespace OpenDevTools.Avalonia.Views.Elements;

internal partial class LayoutView : UserControl
{
    private ElementLayoutViewModel? _activeViewModel;

    public LayoutView()
    {
        InitializeComponent();
        AddHandler(GotFocusEvent, OnLayoutFocusChanged, RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(LostFocusEvent, OnLayoutFocusChanged, RoutingStrategies.Bubble, handledEventsToo: true);
        Unloaded += (_, _) => _activeViewModel?.SetEditing(false);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        _activeViewModel?.SetEditing(false);
        base.OnDataContextChanged(e);
        _activeViewModel = DataContext as ElementLayoutViewModel;
    }

    private void OnLayoutFocusChanged(object? sender, FocusChangedEventArgs e)
    {
        var focused = e.RoutedEvent == GotFocusEvent
            ? e.Source as Visual
            : TopLevel.GetTopLevel(this) is { FocusManager: { } fm }
                ? fm.GetFocusedElement() as Visual
                : null;

        var sawThicknessEditor = false;
        var isInsideThisView = false;
        if (focused is not null)
        {
            foreach (var ancestor in focused.GetSelfAndVisualAncestors())
            {
                if (ancestor is ThicknessEditor)
                {
                    sawThicknessEditor = true;
                }

                if (ReferenceEquals(ancestor, this))
                {
                    isInsideThisView = true;
                    break;
                }
            }
        }

        _activeViewModel?.SetEditing(sawThicknessEditor && isInsideThisView);
    }
}