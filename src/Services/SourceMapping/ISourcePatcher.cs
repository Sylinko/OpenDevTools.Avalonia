namespace ClassicDiagnostics.Avalonia.Services.SourceMapping;

internal sealed record PropertyChangeRecord(
    Guid Id,
    WeakReference<object> Target,
    string TargetDescription,
    string PropertyName,
    string? OldSerializedValue,
    string NewSerializedValue,
    SourceLocation? SourceLocation,
    DateTimeOffset Timestamp);

internal sealed record SourcePatchPreview(
    string FilePath,
    string OriginalSnippet,
    string PatchedSnippet,
    bool HasWarnings,
    string? WarningMessage = null);

internal interface ISourcePatcher
{
    bool CanPatch(SourceLocation location);

    SourcePatchPreview Preview(IReadOnlyList<PropertyChangeRecord> changes);

    void Apply(IReadOnlyList<PropertyChangeRecord> changes);
}