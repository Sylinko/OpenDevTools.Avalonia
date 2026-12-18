using Avalonia.Markup.Xaml;
using ClassicDiagnostics.Avalonia.Controls;
using ClassicDiagnostics.Avalonia.Inspection.Styles;

namespace ClassicDiagnostics.Avalonia.Views.Elements;

internal partial class StylesView : UserControl
{
    public StylesView()
    {
        InitializeComponent();
    }

    private ElementStylesViewModel? ViewModel => DataContext as ElementStylesViewModel;

    private void InitializeComponent()
    {
        AvaloniaXamlLoader.Load(this);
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

    private void OnSetterFilterKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && sender is FilterTextBox box && !string.IsNullOrEmpty(box.Text))
        {
            box.Text = string.Empty;
            e.Handled = true;
        }
    }
}