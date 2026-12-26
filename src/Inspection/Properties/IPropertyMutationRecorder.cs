namespace OpenDevTools.Avalonia.Inspection.Properties;

internal interface IPropertyMutationRecorder
{
    event EventHandler<PropertyMutationRecord>? MutationRecorded;

    event EventHandler? EntriesChanged;

    void RecordMutation(PropertyMutationRecord record);

    bool IsModified(object target, AvaloniaProperty? avaloniaProperty, PropertyEntryKind kind, string name);

    bool CanRevertProperty(object target, AvaloniaProperty? avaloniaProperty, PropertyEntryKind kind, string name)
        => IsModified(target, avaloniaProperty, kind, name);

    bool RevertProperty(object target, AvaloniaProperty? avaloniaProperty, PropertyEntryKind kind, string name);
}

internal sealed class NullPropertyMutationRecorder : IPropertyMutationRecorder
{
    public static readonly NullPropertyMutationRecorder Instance = new();

    public event EventHandler<PropertyMutationRecord>? MutationRecorded
    {
        add { }
        remove { }
    }

    public event EventHandler? EntriesChanged
    {
        add { }
        remove { }
    }

    public void RecordMutation(PropertyMutationRecord record)
    {
    }

    public bool IsModified(object target, AvaloniaProperty? avaloniaProperty, PropertyEntryKind kind, string name) => false;

    public bool RevertProperty(object target, AvaloniaProperty? avaloniaProperty, PropertyEntryKind kind, string name) => false;
}
