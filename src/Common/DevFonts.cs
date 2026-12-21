using Avalonia.Media;

namespace OpenDevTools.Avalonia.Common;

/// <summary>
/// Shared font families used across OpenDevTools views and custom controls.
/// </summary>
internal static class DevFonts
{
    public const string MonospaceName = "Cascadia Mono, Consolas, Menlo, monospace";

    public static FontFamily Monospace { get; } = new(MonospaceName);
}
