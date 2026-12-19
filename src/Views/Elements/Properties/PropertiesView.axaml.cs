using System.Collections.Specialized;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ClassicDiagnostics.Avalonia.Common;
using ClassicDiagnostics.Avalonia.Inspection.Properties;

namespace ClassicDiagnostics.Avalonia.Views.Elements.Properties;

internal partial class PropertiesView : DevUserControl<PropertiesExplorerViewModel>
{
    public PropertiesView()
    {
        InitializeComponent();
    }

    protected override void OnViewModelAttached(PropertiesExplorerViewModel viewModel, CompositeDisposable subscriptions)
    {
        subscriptions.SubscribeCollectionChanged(viewModel.NavigationFrames, OnFramesCollectionChanged);
    }

    private void OnFramesCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Add && ViewModel?.IsColumnsMode is true)
        {
            Dispatcher.UIThread.Post(
                () => ColumnsScroller?.ScrollToEnd(),
                DispatcherPriority.Background);
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        if (e.Key == Key.L && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            AddressBar?.FocusAddressInput();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.F && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            if (vm.IsDrillInMode)
            {
                DrillInPane?.FocusFilterBox();
                e.Handled = true;
                return;
            }

            if (ColumnsScroller?.GetVisualDescendants().OfType<PropertyPaneView>().LastOrDefault() is { } lastPane)
            {
                lastPane.FocusFilterBox();
                e.Handled = true;
                return;
            }
        }

        var isInInput = (e.Source as Visual)?.GetSelfAndVisualAncestors().Any(v => v is TextBox or ComboBox) == true;
        if (isInInput)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Back when vm.CanGoUp:
                vm.NavigateUp();
                e.Handled = true;
                break;
            case Key.Left when e.KeyModifiers.HasFlag(KeyModifiers.Alt) && vm.CanGoBack:
                vm.NavigateBack();
                e.Handled = true;
                break;
            case Key.Right when e.KeyModifiers.HasFlag(KeyModifiers.Alt) && vm.CanGoForward:
                vm.NavigateForward();
                e.Handled = true;
                break;
        }
    }
}
