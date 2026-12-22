using OpenDevTools.Avalonia.Controls;

namespace OpenDevTools.Avalonia.Common;

internal static class DevMenuItems
{
    public static MenuItem Create(string header, DevIconKind iconKind, Action action, bool isEnabled = true) =>
        new()
        {
            Header = header,
            Icon = new DevIcon { Kind = iconKind, Size = 12 },
            Command = new RelayCommand(action),
            IsEnabled = isEnabled,
        };

    public static MenuItem Create(string header, DevIconKind iconKind, ICommand command) =>
        new()
        {
            Header = header,
            Icon = new DevIcon { Kind = iconKind, Size = 12 },
            Command = command,
        };
}
