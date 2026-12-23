using OpenDevTools.Avalonia.Inspection.Resources;

namespace OpenDevTools.Avalonia.Views.Elements;

internal partial class ElementResourcesView : DevUserControl<ElementResourcesViewModel>
{
    public ElementResourcesView()
    {
        InitializeComponent();
    }

    protected override void OnViewModelAttached(ElementResourcesViewModel viewModel, CompositeDisposable subscriptions)
    {
        viewModel.FocusEntryRequested += OnFocusEntryRequested;
        subscriptions.Add(Disposable.Create(() => viewModel.FocusEntryRequested -= OnFocusEntryRequested));
    }

    private void OnFocusEntryRequested(object? sender, ElementResourceEntryViewModel entry)
    {
        Dispatcher.UIThread.Post(
            () =>
            {
                if (ReferenceEquals(ViewModel, sender) && ResourceListBox.IsAttachedToVisualTree())
                {
                    ResourceListBox.ScrollIntoView(entry);
                }
            },
            DispatcherPriority.Loaded);
    }
}
