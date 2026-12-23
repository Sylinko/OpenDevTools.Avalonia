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
        subscriptions.SubscribePropertyChanged(viewModel, OnViewModelPropertyChanged);
        SyncValueEditorControl(viewModel);
    }

    protected override void OnViewModelDetached(ElementResourcesViewModel viewModel)
    {
        if (ResourceValueEditorHost is not null)
        {
            ResourceValueEditorHost.Child = null;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is ElementResourcesViewModel viewModel &&
            e.PropertyName == nameof(ElementResourcesViewModel.SelectedResourceEditorEntry))
        {
            SyncValueEditorControl(viewModel);
        }
    }

    private void SyncValueEditorControl(ElementResourcesViewModel viewModel)
    {
        if (ResourceValueEditorHost is not null)
        {
            ResourceValueEditorHost.Child = viewModel.CreateSelectedResourceEditorControl();
        }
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
