using ClassicDiagnostics.Avalonia.Common;
using ClassicDiagnostics.Avalonia.Inspection.Properties;
using ClassicDiagnostics.Avalonia.Services.SourceMapping;

namespace ClassicDiagnostics.Avalonia.Services.Changes;

internal sealed class DevToolsChangeLedger : ObservableObject, IPropertyMutationRecorder
{
    private readonly ISourceLocator _sourceLocator;
    private readonly object _sync = new();
    private readonly List<PropertyMutationRecord> _records = [];
    private readonly List<ChangeEntry> _entries = [];
    private bool _isReverting;

    public DevToolsChangeLedger(ISourceLocator sourceLocator)
    {
        _sourceLocator = sourceLocator ?? throw new ArgumentNullException(nameof(sourceLocator));
    }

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

    public IReadOnlyList<ChangeEntry> Entries
    {
        get
        {
            lock (_sync)
            {
                return [.. _entries];
            }
        }
    }

    public int PendingCount
    {
        get
        {
            lock (_sync)
            {
                var count = 0;
                foreach (var entry in _entries)
                {
                    if (entry.IsPending && entry.IsTargetAlive)
                    {
                        count++;
                    }
                }

                return count;
            }
        }
    }

    public int TotalCount
    {
        get
        {
            lock (_sync)
            {
                return _entries.Count;
            }
        }
    }

    public bool HasPendingChanges => PendingCount > 0;

    public event EventHandler<PropertyMutationRecord>? MutationRecorded;

    public event EventHandler? EntriesChanged;

    public void RecordMutation(PropertyMutationRecord record)
    {
        if (_isReverting)
        {
            return;
        }

        bool entriesChanged;
        lock (_sync)
        {
            _records.Add(record);
            entriesChanged = ApplyRecordToEntriesLocked(record);
        }

        MutationRecorded?.Invoke(this, record);
        if (entriesChanged)
        {
            NotifyEntriesChanged();
        }
    }

    public bool IsModified(object target, AvaloniaProperty? avaloniaProperty, PropertyEntryKind kind, string name)
    {
        lock (_sync)
        {
            return FindEntryIndexLocked(target, avaloniaProperty, kind, name) >= 0;
        }
    }

    public ChangeEntry? FindEntry(object target, AvaloniaProperty? avaloniaProperty, PropertyEntryKind kind, string name)
    {
        lock (_sync)
        {
            var index = FindEntryIndexLocked(target, avaloniaProperty, kind, name);
            return index >= 0 ? _entries[index] : null;
        }
    }

    public bool Revert(ChangeEntry entry)
    {
        if (!TryRestoreBaseline(entry))
        {
            return false;
        }

        bool removed;
        lock (_sync)
        {
            removed = _entries.Remove(entry);
        }

        if (removed)
        {
            NotifyEntriesChanged();
        }

        return removed;
    }

    public bool RevertProperty(object target, AvaloniaProperty? avaloniaProperty, PropertyEntryKind kind, string name)
    {
        ChangeEntry? entry;
        lock (_sync)
        {
            var index = FindEntryIndexLocked(target, avaloniaProperty, kind, name);
            entry = index >= 0 ? _entries[index] : null;
        }

        return entry is not null && Revert(entry);
    }

    public int RevertForRootTarget(object rootTarget)
    {
        List<ChangeEntry> targets;
        lock (_sync)
        {
            targets = [];
            foreach (var entry in _entries)
            {
                if (entry.RootTargetRef.TryGetTarget(out var root) && ReferenceEquals(root, rootTarget))
                {
                    targets.Add(entry);
                }
            }
        }

        return RevertEntries(targets);
    }

    public int RevertAll()
    {
        List<ChangeEntry> targets;
        lock (_sync)
        {
            targets = [.. _entries];
        }

        return RevertEntries(targets);
    }

    public void MarkApplied(IEnumerable<Guid> entryIds)
    {
        var ids = new HashSet<Guid>(entryIds);
        if (ids.Count == 0)
        {
            return;
        }

        var changed = false;
        lock (_sync)
        {
            foreach (var entry in _entries)
            {
                if (ids.Contains(entry.Id) && entry.Status != ChangeEntryStatus.Applied)
                {
                    entry.Status = ChangeEntryStatus.Applied;
                    changed = true;
                }
            }
        }

        if (changed)
        {
            NotifyEntriesChanged();
        }
    }

    public void MarkPending(IEnumerable<Guid> entryIds)
    {
        var ids = new HashSet<Guid>(entryIds);
        if (ids.Count == 0)
        {
            return;
        }

        var changed = false;
        lock (_sync)
        {
            foreach (var entry in _entries)
            {
                if (ids.Contains(entry.Id) && entry.Status != ChangeEntryStatus.Pending)
                {
                    entry.Status = ChangeEntryStatus.Pending;
                    changed = true;
                }
            }
        }

        if (changed)
        {
            NotifyEntriesChanged();
        }
    }

    public int ClearApplied()
    {
        int removedCount;
        lock (_sync)
        {
            removedCount = _entries.RemoveAll(static entry => entry.IsApplied);
        }

        if (removedCount > 0)
        {
            NotifyEntriesChanged();
        }

        return removedCount;
    }

    public void PruneDeadTargets()
    {
        int removedCount;
        lock (_sync)
        {
            removedCount = _entries.RemoveAll(static entry => !entry.IsTargetAlive);
        }

        if (removedCount > 0)
        {
            NotifyEntriesChanged();
        }
    }

    private int RevertEntries(List<ChangeEntry> targets)
    {
        var reverted = new List<ChangeEntry>();
        foreach (var entry in targets)
        {
            if (TryRestoreBaseline(entry))
            {
                reverted.Add(entry);
            }
        }

        if (reverted.Count == 0)
        {
            return 0;
        }

        lock (_sync)
        {
            foreach (var entry in reverted)
            {
                _entries.Remove(entry);
            }
        }

        NotifyEntriesChanged();
        return reverted.Count;
    }

    private bool TryRestoreBaseline(ChangeEntry entry)
    {
        if (!entry.TargetRef.TryGetTarget(out var target))
        {
            return false;
        }

        _isReverting = true;
        try
        {
            if (entry.IsStyleClassChange && target is StyledElement styledElement)
            {
                if (entry.OriginalClassPresent)
                {
                    if (!styledElement.Classes.Contains(entry.PropertyName))
                    {
                        styledElement.Classes.Add(entry.PropertyName);
                    }
                }
                else
                {
                    styledElement.Classes.Remove(entry.PropertyName);
                }

                return true;
            }

            if (entry.AvaloniaProperty is { } ap && target is AvaloniaObject avaloniaObject)
            {
                if (ap.IsDirect || entry.OriginallyHadLocalValue)
                {
                    avaloniaObject.SetValue(ap, entry.OriginalValue);
                }
                else
                {
                    avaloniaObject.ClearValue(ap);
                }

                return true;
            }

            if (entry.ClrProperty is { CanWrite: true } clrProperty)
            {
                clrProperty.SetValue(target, entry.OriginalValue);
                return true;
            }

            if (entry.ClrField is { IsInitOnly: false, IsLiteral: false } clrField)
            {
                clrField.SetValue(target, entry.OriginalValue);
                return true;
            }

            return false;
        }
        catch
        {
            return false;
        }
        finally
        {
            _isReverting = false;
        }
    }

    private bool ApplyRecordToEntriesLocked(PropertyMutationRecord record)
    {
        var isStyleClass = record.MutationKind is PropertyMutationKind.StyleClassAdd or PropertyMutationKind.StyleClassRemove;
        var existingIndex = FindEntryIndexLocked(record, isStyleClass);

        if (existingIndex >= 0)
        {
            var existing = _entries[existingIndex];
            existing.LastModifiedAt = record.Timestamp;
            existing.LastMutationKind = record.MutationKind;
            existing.Status = ChangeEntryStatus.Pending;

            if (existing.IsStyleClassChange)
            {
                existing.CurrentClassPresent = record.MutationKind == PropertyMutationKind.StyleClassAdd;
                if (existing.CurrentClassPresent == existing.OriginalClassPresent)
                {
                    _entries.RemoveAt(existingIndex);
                }

                return true;
            }

            if (record.MutationKind == PropertyMutationKind.ClearValue)
            {
                existing.IsCleared = true;
                existing.CurrentValue = record.NewValue;
            }
            else
            {
                existing.IsCleared = false;
                existing.CurrentValue = record.NewValue;
            }

            if (HasReturnedToBaseline(existing))
            {
                _entries.RemoveAt(existingIndex);
            }

            return true;
        }

        if (IsNoOpRecord(record, isStyleClass))
        {
            return false;
        }

        var rootTarget = record.RootTarget ?? record.Target;
        var sourceLocation = _sourceLocator.Locate(rootTarget);
        var context = ChangeContextCapture.Capture(record, rootTarget, _sourceLocator);
        var originalClassPresent = isStyleClass && record.MutationKind == PropertyMutationKind.StyleClassRemove;
        var currentClassPresent = isStyleClass && record.MutationKind == PropertyMutationKind.StyleClassAdd;

        var entry = new ChangeEntry(
            Guid.NewGuid(),
            record.Target,
            rootTarget,
            FormatElementDescription(record.Target),
            FormatElementDescription(rootTarget),
            record.PropertyPath,
            record.PropertyName,
            record.EntryKind,
            record.MutationKind,
            record.AvaloniaProperty,
            record.ClrProperty,
            record.ClrField,
            record.IsAttached,
            isStyleClass,
            sourceLocation,
            record.OldValue,
            record.OldPriority,
            record.HadLocalValue,
            originalClassPresent,
            record.NewValue,
            isCleared: record.MutationKind == PropertyMutationKind.ClearValue,
            currentClassPresent,
            record.Timestamp,
            rootTarget.GetType().Name,
            context);

        _entries.Add(entry);
        return true;
    }

    private int FindEntryIndexLocked(PropertyMutationRecord record, bool isStyleClass)
    {
        for (var i = 0; i < _entries.Count; i++)
        {
            var entry = _entries[i];
            if (!entry.TargetRef.TryGetTarget(out var entryTarget) || !ReferenceEquals(entryTarget, record.Target))
            {
                continue;
            }

            if (isStyleClass)
            {
                if (entry.IsStyleClassChange && string.Equals(entry.PropertyName, record.PropertyName, StringComparison.Ordinal))
                {
                    return i;
                }

                continue;
            }

            if (entry.IsStyleClassChange)
            {
                continue;
            }

            if (record.AvaloniaProperty is not null)
            {
                if (ReferenceEquals(entry.AvaloniaProperty, record.AvaloniaProperty))
                {
                    return i;
                }

                continue;
            }

            if (record.MutationKind is PropertyMutationKind.CollectionAdd or
                PropertyMutationKind.CollectionRemove or
                PropertyMutationKind.CollectionMove or
                PropertyMutationKind.DictionaryAdd or
                PropertyMutationKind.DictionaryRemove)
            {
                if (entry.EntryKind == record.EntryKind &&
                    entry.LastMutationKind == record.MutationKind &&
                    string.Equals(entry.PropertyPath, record.PropertyPath, StringComparison.Ordinal))
                {
                    return i;
                }

                continue;
            }

            if (entry.EntryKind == record.EntryKind &&
                string.Equals(entry.PropertyName, record.PropertyName, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }

    private int FindEntryIndexLocked(object target, AvaloniaProperty? avaloniaProperty, PropertyEntryKind kind, string name)
    {
        for (var i = 0; i < _entries.Count; i++)
        {
            var entry = _entries[i];
            if (entry.IsStyleClassChange ||
                !entry.TargetRef.TryGetTarget(out var entryTarget) ||
                !ReferenceEquals(entryTarget, target))
            {
                continue;
            }

            if (avaloniaProperty is not null)
            {
                if (ReferenceEquals(entry.AvaloniaProperty, avaloniaProperty))
                {
                    return i;
                }

                continue;
            }

            if (entry.EntryKind == kind && string.Equals(entry.PropertyName, name, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }

    private static bool IsNoOpRecord(PropertyMutationRecord record, bool isStyleClass)
    {
        if (isStyleClass)
        {
            if (record.MutationKind == PropertyMutationKind.StyleClassAdd && record.OldValue is true)
            {
                return true;
            }

            if (record.MutationKind == PropertyMutationKind.StyleClassRemove && record.OldValue is false)
            {
                return true;
            }

            return false;
        }

        if (record.MutationKind == PropertyMutationKind.ClearValue)
        {
            return !record.HadLocalValue;
        }

        if (record.MutationKind != PropertyMutationKind.SetValue)
        {
            return false;
        }

        if (record.AvaloniaProperty is { IsDirect: false })
        {
            return record.HadLocalValue && ValuesEqual(record.OldValue, record.NewValue);
        }

        return ValuesEqual(record.OldValue, record.NewValue);
    }

    private static bool HasReturnedToBaseline(ChangeEntry entry)
    {
        if (entry.AvaloniaProperty is { IsDirect: false })
        {
            if (!entry.OriginallyHadLocalValue && entry.IsCleared)
            {
                return true;
            }

            if (entry.OriginallyHadLocalValue && !entry.IsCleared && ValuesEqual(entry.CurrentValue, entry.OriginalValue))
            {
                return true;
            }

            return false;
        }

        if (entry.AvaloniaProperty is { IsDirect: true } ||
            entry.ClrProperty is not null ||
            entry.ClrField is not null)
        {
            return ValuesEqual(entry.CurrentValue, entry.OriginalValue);
        }

        return false;
    }

    private static bool ValuesEqual(object? left, object? right)
    {
        return ReferenceEquals(left, right) || Equals(left, right);
    }

    private static string FormatElementDescription(object target)
    {
        var typeName = target.GetType().Name;
        if (target is StyledElement styledElement && !string.IsNullOrEmpty(styledElement.Name))
        {
            return $"{typeName}#{styledElement.Name}";
        }

        return typeName;
    }

    private void NotifyEntriesChanged()
    {
        RaisePropertyChanged(nameof(Entries));
        RaisePropertyChanged(nameof(PendingCount));
        RaisePropertyChanged(nameof(TotalCount));
        RaisePropertyChanged(nameof(HasPendingChanges));
        EntriesChanged?.Invoke(this, EventArgs.Empty);
    }
}
