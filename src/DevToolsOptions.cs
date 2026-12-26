using OpenDevTools.Avalonia.Screenshots;

namespace OpenDevTools.Avalonia;

/// <summary>
/// Describes options used to customize DevTools behavior and appearance.
/// </summary>
public class DevToolsOptions
{
    /// <summary>
    /// Gets or sets the key gesture used to open or activate DevTools.
    /// </summary>
    public KeyGesture Gesture { get; set; } = new(Key.F12);

    /// <summary>
    /// Gets or sets the initial size of the DevTools window when no persisted window size exists.
    /// When <see cref="PersistSettings"/> is <see langword="true"/>, previously saved window dimensions take precedence.
    /// The default value is 1280x720.
    /// </summary>
    public Size Size { get; set; } = new(1280, 720);

    /// <summary>
    /// Gets or sets the startup screen index where the DevTools window will be displayed.
    /// </summary>
    public int? StartupScreenIndex { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether DevTools should display implemented interfaces on element details
    /// when no persisted user preference exists. When <see cref="PersistSettings"/> is <see langword="true"/>,
    /// previously saved settings take precedence.
    /// </summary>
    public bool ShowImplementedInterfaces { get; set; } = true;

    /// <summary>
    /// Gets or sets the directory used to persist DevTools settings.
    /// When <c>null</c> or whitespace, defaults to <c>%LocalAppData%/OpenDevTools.Avalonia</c>
    /// (falling back to the system temporary directory if unavailable).
    /// </summary>
    public string? SettingsDirectory { get; set; }

    /// <summary>
    /// Gets or sets an optional profile key used to isolate persisted settings across projects.
    /// When <c>null</c> or whitespace, settings are shared globally in <c>settings.json</c>.
    /// </summary>
    public string? SettingsProfile { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether DevTools settings are loaded from and saved to disk.
    /// </summary>
    public bool PersistSettings { get; set; } = true;

    /// <summary>
    /// Gets or sets the screenshot handler used to capture selected controls.
    /// </summary>
    public IScreenshotHandler ScreenshotHandler { get; set; } = new FilePickerHandler();

    /// <summary>
    /// Gets or sets an optional callback invoked when DevTools navigates to a source file location.
    /// Receives <c>(filePath, lineNumber, linePosition)</c>. Return <c>true</c> to mark navigation handled
    /// and skip launching an external editor.
    /// </summary>
    public Func<string, int, int, bool>? OpenSourceHandler { get; set; }

    /// <summary>
    /// Gets or sets the initial theme variant for the DevTools window when no persisted user preference exists.
    /// <see cref="global::Avalonia.Styling.ThemeVariant.Light"/> and <see cref="global::Avalonia.Styling.ThemeVariant.Dark"/> select
    /// the corresponding theme; <see langword="null"/> or any other variant follows the host/system theme.
    /// When <see cref="PersistSettings"/> is <see langword="true"/>, previously saved settings take precedence.
    /// </summary>
    public ThemeVariant? ThemeVariant { get; set; }

    /// <summary>
    /// Gets or initializes the kind of diagnostic view shown when DevTools opens.
    /// </summary>
    public DevToolsViewKind LaunchView { get; init; }

    /// <summary>
    /// Gets or initializes the <see cref="HotKeyConfiguration"/> used by DevTools shortcuts.
    /// </summary>
    public HotKeyConfiguration HotKeys { get; init; } = new();

    /// <summary>
    /// Gets or initializes the <see cref="EventRecorderOptions"/> used to configure the routed event flight recorder.
    /// </summary>
    public EventRecorderOptions EventRecorder { get; init; } = new();

    /// <summary>
    /// Gets or initializes the <see cref="ConsoleOptions"/> used to configure the Console log collector and sources.
    /// </summary>
    public ConsoleOptions Console { get; init; } = new();

    /// <summary>
    /// Gets or initializes the <see cref="AiExportOptions"/> used to configure AI-oriented diagnostic exports.
    /// </summary>
    public AiExportOptions AiExport { get; init; } = new();
}