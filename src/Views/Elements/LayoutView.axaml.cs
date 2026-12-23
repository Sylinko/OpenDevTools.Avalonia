using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Inspection.Styles;

namespace OpenDevTools.Avalonia.Views.Elements;

internal partial class LayoutView : DevUserControl<ElementLayoutViewModel>
{
    public LayoutView()
    {
        InitializeComponent();
        AddHandler(GotFocusEvent, OnLayoutFocusChanged, RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(LostFocusEvent, OnLayoutFocusChanged, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    protected override void OnViewModelDetached(ElementLayoutViewModel viewModel)
    {
        viewModel.SetEditing(false);
    }

    protected override void OnUnloaded(RoutedEventArgs e)
    {
        base.OnUnloaded(e);
        ViewModel?.SetEditing(false);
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

        ViewModel?.SetEditing(sawThicknessEditor && isInsideThisView);
    }
}