namespace ClassicDiagnostics.Avalonia;

/// <summary>
/// Specifies the layout density used across DevTools views.
/// </summary>
public enum DevToolsDensity
{
    /// <summary>
    /// High-density layout matching browser DevTools defaults.
    /// </summary>
    Compact,

    /// <summary>
    /// Relaxed layout with taller rows and larger interactive controls.
    /// </summary>
    Comfortable,

    /// <summary>
    /// Spacious layout with extra row height and larger text.
    /// </summary>
    Large,
}

/// <summary>
/// Specifies the preferred color theme for DevTools.
/// </summary>
public enum DevToolsThemePreference
{
    /// <summary>
    /// Follows the host application or operating system theme.
    /// </summary>
    System,

    /// <summary>
    /// Forces the light theme.
    /// </summary>
    Light,

    /// <summary>
    /// Forces the dark theme.
    /// </summary>
    Dark,
}
