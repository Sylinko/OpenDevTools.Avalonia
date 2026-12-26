using Avalonia;
using OpenDevTools.Avalonia.Inspection.Properties;

namespace OpenDevTools.Avalonia.Tests.Inspection;

internal sealed class InMemoryPropertyMutationRecorder : IPropertyMutationRecorder
{
    public List<PropertyMutationRecord> Records { get; } = [];

    public event EventHandler<PropertyMutationRecord>? MutationRecorded;

    public event EventHandler? EntriesChanged;

    public void RecordMutation(PropertyMutationRecord record)
    {
        Records.Add(record);
        MutationRecorded?.Invoke(this, record);
        EntriesChanged?.Invoke(this, EventArgs.Empty);
    }

    public bool IsModified(object target, AvaloniaProperty? avaloniaProperty, PropertyEntryKind kind, string name) => false;

    public bool RevertProperty(object target, AvaloniaProperty? avaloniaProperty, PropertyEntryKind kind, string name) => false;
}
