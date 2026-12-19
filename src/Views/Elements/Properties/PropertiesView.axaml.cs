using System.Collections.Specialized;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ClassicDiagnostics.Avalonia.Inspection.Properties;

namespace ClassicDiagnostics.Avalonia.Views.Elements.Properties;

internal partial class PropertiesView : UserControl
{
    private PropertiesExplorerViewModel? _subscribedViewModel;

    public PropertiesView()
    {
        InitializeComponent();
    }

    public PropertiesExplorerViewModel? ViewModel => DataContext as PropertiesExplorerViewModel;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Subscribe(DataContext as PropertiesExplorerViewModel);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Unsubscribe();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        Subscribe(DataContext as PropertiesExplorerViewModel);
    }

    private void Subscribe(PropertiesExplorerViewModel? vm)
    {
        if (ReferenceEquals(_subscribedViewModel, vm))
        {
            return;
        }

        Unsubscribe();
        if (vm is not null)
        {
            _subscribedViewModel = vm;
            vm.NavigationFrames.CollectionChanged += OnFramesCollectionChanged;
        }
    }

    private void Unsubscribe()
    {
        if (_subscribedViewModel is null)
        {
            return;
        }

        _subscribedViewModel.NavigationFrames.CollectionChanged -= OnFramesCollectionChanged;
        _subscribedViewModel = null;
    }

    private void OnFramesCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Add && ViewModel?.IsColumnsMode == true)
        {
            Dispatcher.UIThread.Post(
                () => ColumnsScroller?.ScrollToEnd(),
                DispatcherPriority.Background);
        }
    }

    private void OnViewKeyDown(object? sender, KeyEventArgs e)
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

        if (e.Key == Key.Back && vm.CanGoUp)
        {
            vm.NavigateUp();
            e.Handled = true;
        }
        else if (e.Key == Key.Left && e.KeyModifiers.HasFlag(KeyModifiers.Alt) && vm.CanGoBack)
        {
            vm.NavigateBack();
            e.Handled = true;
        }
        else if (e.Key == Key.Right && e.KeyModifiers.HasFlag(KeyModifiers.Alt) && vm.CanGoForward)
        {
            vm.NavigateForward();
            e.Handled = true;
        }
    }

    private void InitializeComponent()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
