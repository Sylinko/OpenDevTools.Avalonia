namespace ClassicDiagnostics.Avalonia.Services.SourceMapping;

internal sealed record SourceLocation(
    string? FilePath,
    Uri? SourceUri,
    int LineNumber,
    int LinePosition,
    SourceOriginKind OriginKind,
    string? OwnerContext = null)
{
    public bool IsLocalFile => !string.IsNullOrEmpty(FilePath) && File.Exists(FilePath);

    public string FileName => !string.IsNullOrEmpty(FilePath)
        ? Path.GetFileName(FilePath)
        : SourceUri is not null
            ? Path.GetFileName(SourceUri.LocalPath)
            : "(unknown)";

    public string DisplayText
    {
        get
        {
            var location = LineNumber <= 0
                ? FileName
                : LinePosition > 0
                    ? $"{FileName}:{LineNumber},{LinePosition}"
                    : $"{FileName}:{LineNumber}";

            return string.IsNullOrEmpty(OwnerContext)
                ? location
                : $"{location} ({OwnerContext})";
        }
    }
}