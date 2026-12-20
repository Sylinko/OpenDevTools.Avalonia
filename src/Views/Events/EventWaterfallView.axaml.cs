namespace ClassicDiagnostics.Avalonia.Views.Events;

internal partial class EventWaterfallView : UserControl
{
    public EventWaterfallView()
    {
        InitializeComponent();
    }

    public EventWaterfallViewModel? ViewModel => DataContext as EventWaterfallViewModel;
}
