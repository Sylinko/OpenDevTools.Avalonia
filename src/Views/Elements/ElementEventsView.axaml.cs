using OpenDevTools.Avalonia.Controls;

namespace OpenDevTools.Avalonia.Views.Elements;

internal partial class ElementEventsView : DevUserControl<ElementEventsViewModel>
{
    public ElementEventsView()
    {
        InitializeComponent();
    }

    protected override void OnViewModelAttached(ElementEventsViewModel viewModel, CompositeDisposable subscriptions)
    {
        if (ElementEventsSplitGrid is not null && ElementEventsSplitter is not null)
        {
            subscriptions.Add(SplitterPersistence.AttachRowPixelHeight(
                ElementEventsSplitGrid,
                rowIndex: 3,
                ElementEventsSplitter,
                () => viewModel.Settings.ElementEventsWaterfallHeight,
                height => viewModel.Settings.ElementEventsWaterfallHeight = height));
        }
    }

    public void FocusFilterBox()
    {
        ElementEventsFilterBox?.Focus();
        ElementEventsFilterBox?.SelectAll();
    }
}
