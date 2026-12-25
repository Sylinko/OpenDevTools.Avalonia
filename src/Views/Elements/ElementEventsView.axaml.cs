namespace OpenDevTools.Avalonia.Views.Elements;

internal partial class ElementEventsView : DevUserControl<ElementEventsViewModel>
{
    public ElementEventsView()
    {
        InitializeComponent();
    }

    public void FocusFilterBox()
    {
        ElementEventsFilterBox?.Focus();
        ElementEventsFilterBox?.SelectAll();
    }
}
