using OpenDevTools.Avalonia.Inspection.Properties;
using OpenDevTools.Avalonia.Inspection.Properties.Collections;
using OpenDevTools.Avalonia.Inspection.Properties.ValueSource;
using OpenDevTools.Avalonia.Internals;
using OpenDevTools.Avalonia.Services.SourceMapping;

namespace OpenDevTools.Avalonia.Services.Changes;

internal sealed class DevToolsChangeLedger(ISourceLocator sourceLocator) : ObservableObject, IPropertyMutationRecorder
{
    private readonly ISourceLocator _sourceLocator = sourceLocator ?? throw new ArgumentNullException(nameof(sourceLocator));
    private readonly Lock _sync = new();
    private readonly List<ChangeEntry> _entries = [];
    private int _revertDepth;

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
                    if (entry is { IsPending: true, IsTargetAlive: true })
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
        var isStyleClass = record.MutationKind is PropertyMutationKind.StyleClassAdd or PropertyMutationKind.StyleClassRemove;
        bool entriesChanged;
        Action? postLockNotify;

        lock (_sync)
        {
            if (_revertDepth > 0)
            {
                return;
            }

            var existingIndex = FindEntryIndexLocked(record, isStyleClass);
            if (existingIndex >= 0)
            {
                postLockNotify = ApplyUpdateToExistingLocked(existingIndex, record);
                entriesChanged = true;
            }
            else if (IsNoOpRecord(record, isStyleClass))
            {
                entriesChanged = false;
                postLockNotify = null;
            }
            else
            {
                // Capture source location and tree context outside _sync (PDB/PE disk I/O + visual tree walk).
                entriesChanged = false;
                postLockNotify = null;
                goto CaptureNewEntry;
            }
        }

        postLockNotify?.Invoke();
        MutationRecorded?.Invoke(this, record);
        if (entriesChanged)
        {
            NotifyEntriesChanged();
        }

        return;

        CaptureNewEntry:
        var rootTarget = record.RootTarget ?? record.Target;
        var sourceLocation = record is { Target: IResourceDictionary resDict, DictionaryKey: { } resKey } ?
            _sourceLocator.LocateResource(resDict, resKey) ?? _sourceLocator.Locate(rootTarget) :
            _sourceLocator.Locate(rootTarget);
        var context = ChangeContextCapture.Capture(record, rootTarget, _sourceLocator);
        var originalClassPresent = isStyleClass && record.MutationKind == PropertyMutationKind.StyleClassRemove;
        var currentClassPresent = isStyleClass && record.MutationKind == PropertyMutationKind.StyleClassAdd;

        lock (_sync)
        {
            if (_revertDepth > 0)
            {
                return;
            }

            var existingIndex = FindEntryIndexLocked(record, isStyleClass);
            if (existingIndex >= 0)
            {
                postLockNotify = ApplyUpdateToExistingLocked(existingIndex, record);
                entriesChanged = true;
            }
            else if (IsNoOpRecord(record, isStyleClass))
            {
                entriesChanged = false;
                postLockNotify = null;
            }
            else
            {
                var initialOriginalDetached = record.OldExpression is not null &&
                    record.MutationKind is PropertyMutationKind.SetExpression or
                        PropertyMutationKind.DetachExpression or
                        PropertyMutationKind.ClearValue;
                var targetDescription = !string.IsNullOrEmpty(record.ResourceOwnerLabel) ?
                    record.ResourceOwnerLabel :
                    FormatElementDescription(record.Target);
                var rootElementDescription = ReferenceEquals(record.Target, rootTarget) &&
                    !string.IsNullOrEmpty(record.ResourceOwnerLabel) ?
                        record.ResourceOwnerLabel :
                        FormatElementDescription(rootTarget);
                var originallyHadDictionaryKey = record.MutationKind != PropertyMutationKind.DictionaryAdd;
                var entry = new ChangeEntry(
                    Guid.NewGuid(),
                    record.Target,
                    rootTarget,
                    targetDescription,
                    rootElementDescription,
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
                    context,
                    originalExpression: record.OldExpression,
                    currentExpression: record.NewExpression,
                    wasOriginalExpressionDetached: initialOriginalDetached,
                    dictionaryKey: record.DictionaryKey,
                    originallyHadDictionaryKey: originallyHadDictionaryKey,
                    resourceOwnerLabel: record.ResourceOwnerLabel,
                    resourceThemeVariant: record.ResourceThemeVariant);

                _entries.Add(entry);
                entriesChanged = true;
                postLockNotify = null;
            }
        }

        postLockNotify?.Invoke();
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

    public bool CanRevertProperty(object target, AvaloniaProperty? avaloniaProperty, PropertyEntryKind kind, string name)
    {
        return FindEntry(target, avaloniaProperty, kind, name)?.CanRevert ?? false;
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

    public int RevertAll() => RevertAll(out _);

    public int RevertAll(out Action? undoAction)
    {
        List<ChangeEntry> targets;
        lock (_sync)
        {
            targets = [.. _entries];
        }

        var reverted = RevertEntriesWithList(targets);
        if (reverted.Count == 0)
        {
            undoAction = null;
            return 0;
        }

        var undone = false;
        undoAction = () =>
        {
            if (undone)
            {
                return;
            }

            undone = true;
            RestoreRevertedEntries(reverted);
        };
        return reverted.Count;
    }

    public void MarkApplied(IEnumerable<Guid> entryIds)
    {
        var ids = new HashSet<Guid>(entryIds);
        if (ids.Count == 0)
        {
            return;
        }

        var toNotify = new List<ChangeEntry>();
        lock (_sync)
        {
            foreach (var entry in _entries)
            {
                if (ids.Contains(entry.Id) && entry.TrySetStatusSilent(ChangeEntryStatus.Applied))
                {
                    toNotify.Add(entry);
                }
            }
        }

        foreach (var entry in toNotify)
        {
            entry.NotifyStatusChanged();
        }

        if (toNotify.Count > 0)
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

        var toNotify = new List<ChangeEntry>();
        lock (_sync)
        {
            foreach (var entry in _entries)
            {
                if (ids.Contains(entry.Id) && entry.TrySetStatusSilent(ChangeEntryStatus.Pending))
                {
                    toNotify.Add(entry);
                }
            }
        }

        foreach (var entry in toNotify)
        {
            entry.NotifyStatusChanged();
        }

        if (toNotify.Count > 0)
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

    private int RevertEntries(List<ChangeEntry> targets) => RevertEntriesWithList(targets).Count;

    private List<ChangeEntry> RevertEntriesWithList(List<ChangeEntry> targets)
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
            return reverted;
        }

        lock (_sync)
        {
            foreach (var entry in reverted)
            {
                _entries.Remove(entry);
            }
        }

        NotifyEntriesChanged();
        return reverted;
    }

    private void RestoreRevertedEntries(List<ChangeEntry> reverted)
    {
        var restored = new List<ChangeEntry>();
        foreach (var entry in reverted)
        {
            if (TryReapplyCurrent(entry))
            {
                restored.Add(entry);
            }
        }

        if (restored.Count == 0)
        {
            return;
        }

        lock (_sync)
        {
            foreach (var entry in restored)
            {
                if (!_entries.Contains(entry))
                {
                    _entries.Add(entry);
                }
            }
        }

        NotifyEntriesChanged();
    }

    private bool TryReapplyCurrent(ChangeEntry entry)
    {
        if (!entry.TargetRef.TryGetTarget(out var target))
        {
            return false;
        }

        lock (_sync)
        {
            _revertDepth++;
        }

        try
        {
            if (entry.IsStyleClassChange && target is StyledElement styledElement)
            {
                if (entry.CurrentClassPresent)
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
                if (entry.CurrentExpression?.Recipe is { } curRecipe)
                {
                    return AvaloniaInternals.TryApplyExpression(avaloniaObject, ap, curRecipe, out _);
                }

                if (entry.IsCleared && !ap.IsDirect)
                {
                    AvaloniaInternals.ClearValueAndDetachLocalBindings(avaloniaObject, ap);
                    return true;
                }

                avaloniaObject.SetValue(ap, entry.CurrentValue);
                return true;
            }

            if (entry.ClrProperty is { CanWrite: true } clrProperty)
            {
                clrProperty.SetValue(target, entry.CurrentValue);
                return true;
            }

            if (entry.ClrField is { IsInitOnly: false, IsLiteral: false } clrField)
            {
                clrField.SetValue(target, entry.CurrentValue);
                return true;
            }

            if (entry is { EntryKind: PropertyEntryKind.DictionaryEntry, DictionaryKey: { } dictKey })
            {
                if (target is IResourceDictionary resourceDictionary)
                {
                    if (resourceDictionary.IsReadOnly)
                    {
                        return false;
                    }

                    if (entry.IsCleared)
                    {
                        resourceDictionary.Remove(dictKey);
                    }
                    else
                    {
                        resourceDictionary[dictKey] = entry.CurrentValue;
                    }

                    return true;
                }

                if (CollectionAdapterRegistry.TryCreate(target) is { } adapter)
                {
                    return entry.IsCleared
                        ? adapter.TryRemove(dictKey, out _, out _)
                        : adapter.TrySetValue(dictKey, entry.CurrentValue, out _);
                }
            }

            return false;
        }
        catch
        {
            return false;
        }
        finally
        {
            lock (_sync)
            {
                _revertDepth--;
            }
        }
    }

    private bool TryRestoreBaseline(ChangeEntry entry)
    {
        if (!entry.TargetRef.TryGetTarget(out var target))
        {
            return false;
        }

        lock (_sync)
        {
            _revertDepth++;
        }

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
                if (entry.OriginalExpression is { } origExpr)
                {
                    if (!entry.WasOriginalExpressionDetached)
                    {
                        if (AvaloniaInternals.TryUpdateBindingTarget(avaloniaObject, ap))
                        {
                            return true;
                        }

                        return origExpr.Recipe is { } fallbackRecipe &&
                            AvaloniaInternals.TryApplyExpression(avaloniaObject, ap, fallbackRecipe, out _);
                    }

                    return origExpr.Recipe is { } replayRecipe &&
                        AvaloniaInternals.TryApplyExpression(avaloniaObject, ap, replayRecipe, out _);
                }

                if (ap.IsDirect)
                {
                    avaloniaObject.SetValue(ap, entry.OriginalValue);
                    return true;
                }

                if (entry.OriginallyHadLocalValue)
                {
                    AvaloniaInternals.ClearValueAndDetachLocalBindings(avaloniaObject, ap);
                    avaloniaObject.SetValue(ap, entry.OriginalValue);
                    return true;
                }

                AvaloniaInternals.ClearValueAndDetachLocalBindings(avaloniaObject, ap);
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

            if (entry is { EntryKind: PropertyEntryKind.DictionaryEntry, DictionaryKey: { } dictKey })
            {
                if (target is IResourceDictionary resourceDictionary)
                {
                    if (resourceDictionary.IsReadOnly)
                    {
                        return false;
                    }

                    if (entry.OriginallyHadDictionaryKey)
                    {
                        resourceDictionary[dictKey] = entry.OriginalValue;
                    }
                    else
                    {
                        resourceDictionary.Remove(dictKey);
                    }

                    return true;
                }

                if (CollectionAdapterRegistry.TryCreate(target) is { } adapter)
                {
                    return entry.OriginallyHadDictionaryKey ?
                        adapter.TrySetValue(dictKey, entry.OriginalValue, out _) :
                        adapter.TryRemove(dictKey, out _, out _);
                }
            }

            return false;
        }
        catch
        {
            return false;
        }
        finally
        {
            lock (_sync)
            {
                _revertDepth--;
            }
        }
    }

    private Action? ApplyUpdateToExistingLocked(int existingIndex, PropertyMutationRecord record)
    {
        var existing = _entries[existingIndex];
        var timestamp = record.Timestamp;
        var mutationKind = record.MutationKind;

        if (existing.IsStyleClassChange)
        {
            var nextClassPresent = mutationKind == PropertyMutationKind.StyleClassAdd;
            if (nextClassPresent == existing.OriginalClassPresent)
            {
                _entries.RemoveAt(existingIndex);
            }

            return existing.ApplyStyleClassUpdateSilent(timestamp, mutationKind, nextClassPresent);
        }

        var nextIsCleared = mutationKind == PropertyMutationKind.ClearValue;
        var nextValue = record.NewValue;
        var nextExpression = record.NewExpression;
        var markOriginalDetached = existing.OriginalExpression is not null &&
            mutationKind is PropertyMutationKind.SetExpression or
                PropertyMutationKind.DetachExpression or
                PropertyMutationKind.ClearValue;
        if (HasReturnedToBaseline(existing, nextIsCleared, nextValue, nextExpression))
        {
            _entries.RemoveAt(existingIndex);
        }

        return existing.ApplyValueUpdateSilent(
            timestamp,
            mutationKind,
            nextIsCleared,
            nextValue,
            nextExpression,
            markOriginalDetached);
    }

    private int FindEntryIndexLocked(PropertyMutationRecord record, bool isStyleClass)
    {
        // Structural collection/dictionary mutations are kept as distinct entries
        // so consecutive additions, removals, or moves do not overwrite each other.
        // DictionaryEntry edits and additions sharing the same target + key coalesce so
        // overriding locally and then tweaking the value stays a single reversible entry.
        var isCoalescibleDictionaryEntry =
            record is
            {
                EntryKind: PropertyEntryKind.DictionaryEntry, DictionaryKey: not null,
                MutationKind: PropertyMutationKind.SetValue or PropertyMutationKind.DictionaryAdd
            };
        if (!isCoalescibleDictionaryEntry &&
            record.MutationKind is PropertyMutationKind.CollectionAdd or
                PropertyMutationKind.CollectionRemove or
                PropertyMutationKind.CollectionMove or
                PropertyMutationKind.DictionaryAdd or
                PropertyMutationKind.DictionaryRemove)
        {
            return -1;
        }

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

            if (isCoalescibleDictionaryEntry &&
                entry.EntryKind == PropertyEntryKind.DictionaryEntry &&
                Equals(entry.DictionaryKey, record.DictionaryKey))
            {
                return i;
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
            return record switch
            {
                { MutationKind: PropertyMutationKind.StyleClassAdd, OldValue: true } or
                    { MutationKind: PropertyMutationKind.StyleClassRemove, OldValue: false } => true,
                _ => false
            };
        }

        if (record.MutationKind == PropertyMutationKind.SetExpression)
        {
            return record.OldExpression is not null && record.OldExpression.EquivalentTo(record.NewExpression);
        }

        if (record.MutationKind == PropertyMutationKind.DetachExpression)
        {
            return record.OldExpression is null;
        }

        if (record.MutationKind == PropertyMutationKind.ClearValue)
        {
            return record is { HadLocalValue: false, OldExpression: null };
        }

        if (record.MutationKind != PropertyMutationKind.SetValue)
        {
            return false;
        }

        if (record.OldExpression is not null)
        {
            return false;
        }

        if (record.AvaloniaProperty is { IsDirect: false })
        {
            return record.HadLocalValue && ValuesEqual(record.OldValue, record.NewValue);
        }

        return ValuesEqual(record.OldValue, record.NewValue);
    }

    private static bool HasReturnedToBaseline(
        ChangeEntry entry,
        bool isCleared,
        object? currentValue,
        PropertyExpressionSnapshot? currentExpression)
    {
        if (entry.OriginalExpression is not null)
        {
            return !isCleared && entry.OriginalExpression.EquivalentTo(currentExpression);
        }

        if (currentExpression is not null)
        {
            return false;
        }

        if (entry.AvaloniaProperty is { IsDirect: false })
        {
            if (!entry.OriginallyHadLocalValue && isCleared)
            {
                return true;
            }

            if (entry.OriginallyHadLocalValue && !isCleared && ValuesEqual(currentValue, entry.OriginalValue))
            {
                return true;
            }

            return false;
        }

        if (entry is { EntryKind: PropertyEntryKind.DictionaryEntry, OriginallyHadDictionaryKey: false })
        {
            return false;
        }

        if (entry.AvaloniaProperty is { IsDirect: true } ||
            entry.ClrProperty is not null ||
            entry.ClrField is not null ||
            entry.EntryKind is PropertyEntryKind.CollectionItem or PropertyEntryKind.DictionaryEntry)
        {
            return ValuesEqual(currentValue, entry.OriginalValue);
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
