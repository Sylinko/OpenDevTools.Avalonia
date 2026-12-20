using Avalonia.Media;

namespace ClassicDiagnostics.Avalonia.Controls;

internal enum DevToolTipTone
{
    Default,
    Accent,
    Warn,
}

/// <summary>
/// Structured tooltip content rendered with an optional fixed eyebrow row (badge and role),
/// bold/semantic-colored title, optional description body, and optional muted/monospace detail line.
/// </summary>
internal sealed record DevToolTipContent(
    string Title,
    string? Description = null,
    string? Detail = null,
    DevToolTipTone Tone = DevToolTipTone.Default,
    string? BadgeText = null,
    IBrush? AccentDotBrush = null,
    bool IsDetailMonospace = false,
    string? RoleText = null)
{
    public bool HasEyebrow => !string.IsNullOrEmpty(BadgeText) || !string.IsNullOrEmpty(RoleText);

    public bool HasBadge => !string.IsNullOrEmpty(BadgeText);

    public bool HasRole => !string.IsNullOrEmpty(RoleText);

    public bool HasDescription => !string.IsNullOrEmpty(Description);

    public bool HasDetail => !string.IsNullOrEmpty(Detail);

    public bool HasAccentDot => AccentDotBrush is not null;

    public bool IsAccent => Tone == DevToolTipTone.Accent;

    public bool IsWarn => Tone == DevToolTipTone.Warn;

    public bool IsTitleAccent => !HasRole && IsAccent;

    public bool IsTitleWarn => !HasRole && IsWarn;
}
