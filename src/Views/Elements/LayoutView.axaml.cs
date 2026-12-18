using Avalonia.Markup.Xaml;

namespace ClassicDiagnostics.Avalonia.Views.Elements;

internal partial class LayoutView : UserControl
{
    public LayoutView()
    {
        InitializeComponent();
    }

    private void InitializeComponent()
    {
        AvaloniaXamlLoader.Load(this);
    }
}