using OpenDevTools.Avalonia.Inspection.Styles;

namespace OpenDevTools.Avalonia.Views.Elements;

internal partial class StylesView : DevUserControl<ElementStylesViewModel>
{
    public StylesView()
    {
        InitializeComponent();
    }

    public void FocusFilterBox()
    {
        SetterFilterBox?.Focus();
        SetterFilterBox?.SelectAll();
    }

    private void OnAddClassKeyDown(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                ViewModel?.AddClass();
                e.Handled = true;
                break;
            case Key.Escape when sender is TextBox box:
                box.Text = string.Empty;
                e.Handled = true;
                break;
        }
    }

    private void OnAddPseudoClassKeyDown(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                ViewModel?.AddPseudoClass();
                e.Handled = true;
                break;
            case Key.Escape when sender is TextBox box:
                box.Text = string.Empty;
                e.Handled = true;
                break;
        }
    }
}