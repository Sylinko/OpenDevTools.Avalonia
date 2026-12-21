using OpenDevTools.Avalonia.Common;

namespace OpenDevTools.Avalonia.Services;

internal sealed class LiveRefreshHoldService : ObservableObject
{
    private bool _isHeld;

    public bool IsHeld => _isHeld;

    public event EventHandler? HoldChanged;

    public void SetHeld(bool isHeld)
    {
        if (SetProperty(ref _isHeld, isHeld, nameof(IsHeld)))
        {
            HoldChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
