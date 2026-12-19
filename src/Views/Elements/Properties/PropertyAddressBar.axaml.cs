using Avalonia.Interactivity;
using Avalonia.Threading;
using ClassicDiagnostics.Avalonia.Common;
using ClassicDiagnostics.Avalonia.Inspection.Properties;

namespace ClassicDiagnostics.Avalonia.Views.Elements.Properties;

internal partial class PropertyAddressBar : DevUserControl<PropertiesExplorerViewModel>
{
    public PropertyAddressBar()
    {
        InitializeComponent();
    }

    public void FocusAddressInput()
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        vm.BeginEditAddress();
        FocusAndSelectAddressBox();
    }

    protected override void OnViewModelAttached(PropertiesExplorerViewModel viewModel, CompositeDisposable subscriptions)
    {
        subscriptions.SubscribePropertyChanged(viewModel, OnViewModelPropertyChanged);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PropertiesExplorerViewModel.IsEditingAddress) &&
            ViewModel?.IsEditingAddress is true)
        {
            FocusAndSelectAddressBox();
        }
    }

    private void FocusAndSelectAddressBox()
    {
        Dispatcher.UIThread.Post(
            () =>
            {
                if (AddressTextBox is { IsVisible: true } box)
                {
                    box.Focus();
                    box.SelectAll();
                }
            },
            DispatcherPriority.Input);
    }

    private void OnAddressBoxPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (ViewModel is not { IsEditingAddress: false } vm)
        {
            return;
        }

        if (e.Source is Visual source && source is not Button && source.DataContext is not PropertiesExplorerViewModel.AddressBreadcrumbSegment)
        {
            // Only enter edit mode when clicking empty area inside the address bar box.
            if (e.Source is Border or Panel or ScrollViewer or ItemsControl)
            {
                vm.BeginEditAddress();
                e.Handled = true;
            }
        }
    }

    private void OnAddressTextBoxKeyDown(object? sender, KeyEventArgs e)
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Enter:
                vm.CommitAddressEdit();
                e.Handled = true;
                break;
            case Key.Escape:
                vm.CancelAddressEdit();
                e.Handled = true;
                break;
        }
    }

    private void OnAddressTextBoxLostFocus(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is { IsEditingAddress: true, HasAddressError: false } vm)
        {
            vm.CancelAddressEdit();
        }
    }
}
