namespace OpenDevTools.Avalonia.Services.SourceMapping;

internal sealed record SourceNavigationResult(
    bool Success,
    string? ErrorMessage = null,
    string? LaunchedTarget = null);

internal sealed record ExternalEditorLaunchSpec(
    string FileName,
    string Arguments,
    bool UseShellExecute,
    string DisplayName,
    IReadOnlyList<string>? ArgumentList = null,
    string? ValidationError = null);

internal interface ISourceNavigationService
{
    ExternalEditorKind DetectedEditor { get; }

    string DetectedEditorDisplayName { get; }

    bool CanOpen(SourceLocation? location);

    string GetOpenActionLabel(SourceLocation location);

    SourceNavigationResult Open(SourceLocation location);
}
