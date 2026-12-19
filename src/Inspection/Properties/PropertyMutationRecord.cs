namespace ClassicDiagnostics.Avalonia.Inspection.Properties;

internal sealed record PropertyMutationRecord(
    object Target,
    string PropertyPath,
    string PropertyName,
    AvaloniaProperty? AvaloniaProperty,
    object? OldValue,
    object? NewValue,
    DateTimeOffset Timestamp);
