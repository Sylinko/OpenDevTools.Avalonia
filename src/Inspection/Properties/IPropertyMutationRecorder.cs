namespace ClassicDiagnostics.Avalonia.Inspection.Properties;

internal interface IPropertyMutationRecorder
{
    IReadOnlyList<PropertyMutationRecord> Records { get; }

    event EventHandler<PropertyMutationRecord>? MutationRecorded;

    void RecordMutation(PropertyMutationRecord record);
}

internal sealed class InMemoryPropertyMutationRecorder : IPropertyMutationRecorder
{
    private readonly object _sync = new();
    private readonly List<PropertyMutationRecord> _records = [];

    public IReadOnlyList<PropertyMutationRecord> Records
    {
        get
        {
            lock (_sync)
            {
                return [.. _records];
            }
        }
    }

    public event EventHandler<PropertyMutationRecord>? MutationRecorded;

    public void RecordMutation(PropertyMutationRecord record)
    {
        lock (_sync)
        {
            _records.Add(record);
        }

        MutationRecorded?.Invoke(this, record);
    }
}

internal sealed class NullPropertyMutationRecorder : IPropertyMutationRecorder
{
    public static readonly NullPropertyMutationRecorder Instance = new();

    public IReadOnlyList<PropertyMutationRecord> Records => [];

    public event EventHandler<PropertyMutationRecord>? MutationRecorded
    {
        add { }
        remove { }
    }

    public void RecordMutation(PropertyMutationRecord record)
    {
    }
}
