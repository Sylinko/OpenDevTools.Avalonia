using Avalonia.Controls.Primitives;
using Avalonia.Markup.Xaml;
using Avalonia.VisualTree;
using ClassicDiagnostics.Avalonia.Inspection.Properties;

namespace ClassicDiagnostics.Avalonia.Views.Elements.Properties;

internal partial class PropertyPaneView : UserControl
{
    private PropertyPaneViewModel? _subscribedPane;

    public PropertyPaneView()
    {
        InitializeComponent();
    }

    public PropertyPaneViewModel? ViewModel => DataContext as PropertyPaneViewModel;

    public void FocusFilterBox()
    {
        PaneFilterBox?.Focus();
        PaneFilterBox?.SelectAll();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Subscribe(DataContext as PropertyPaneViewModel);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Unsubscribe();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        Subscribe(DataContext as PropertyPaneViewModel);
    }

    private void Subscribe(PropertyPaneViewModel? pane)
    {
        if (ReferenceEquals(_subscribedPane, pane))
        {
            return;
        }

        Unsubscribe();
        if (pane is not null)
        {
            _subscribedPane = pane;
            pane.ScrollToEntryRequested += OnScrollToEntryRequested;
        }
    }

    private void Unsubscribe()
    {
        if (_subscribedPane is null)
        {
            return;
        }

        _subscribedPane.ScrollToEntryRequested -= OnScrollToEntryRequested;
        _subscribedPane = null;
    }

    private void OnScrollToEntryRequested(object? sender, PropertyEntry entry)
    {
        PropertyList?.ScrollIntoView(entry);
    }

    private void OnPropertyListDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (ViewModel is not { } pane)
        {
            return;
        }

        if (IsInsideInteractiveEditor(e.Source as Visual))
        {
            return;
        }

        if (FindEntryFromSource(e.Source as Visual) is { CanDrillIn: true } entry)
        {
            pane.RequestOpenEntry(entry);
            e.Handled = true;
        }
    }

    private void OnPropertyListKeyDown(object? sender, KeyEventArgs e)
    {
        if (ViewModel is not { SelectedEntry: { CanDrillIn: true } selected } pane)
        {
            return;
        }

        if (IsInsideInteractiveEditor(e.Source as Visual))
        {
            return;
        }

        if (e.Key is Key.Enter or Key.Right)
        {
            pane.RequestOpenEntry(selected);
            e.Handled = true;
        }
    }

    private static bool IsInsideInteractiveEditor(Visual? source)
    {
        if (source is null)
        {
            return false;
        }

        return source.GetSelfAndVisualAncestors().Any(v =>
            v is TextBox or CheckBox or ComboBox or Button or ToggleButton);
    }

    private static PropertyEntry? FindEntryFromSource(Visual? source)
    {
        return source?
            .GetSelfAndVisualAncestors()
            .OfType<ListBoxItem>()
            .Select(item => item.DataContext as PropertyEntry)
            .FirstOrDefault(e => e is not null);
    }

    private void InitializeComponent()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
