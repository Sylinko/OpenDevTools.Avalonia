using System.Reflection;
using OpenDevTools.Avalonia.Inspection.Properties;
using OpenDevTools.Avalonia.Inspection.Properties.Collections;
using OpenDevTools.Avalonia.Inspection.Properties.ValueSource;
using OpenDevTools.Avalonia.Services.SourceMapping;

namespace OpenDevTools.Avalonia.Services.Changes;

internal enum ChangeEntryStatus
{
    Pending,
    Applied,
}

internal sealed class ChangeEntry : ObservableObject
{
    private object? _currentValue;
    private PropertyExpressionSnapshot? _currentExpression;
    private bool _wasOriginalExpressionDetached;
    private bool _isCleared;
    private bool _currentClassPresent;
    private DateTimeOffset _lastModifiedAt;
    private ChangeEntryStatus _status;
    private bool _isSelectedForExport = true;

    public ChangeEntry(
        Guid id,
        object target,
        object rootTarget,
        string targetDescription,
        string rootElementDescription,
        string propertyPath,
        string propertyName,
        PropertyEntryKind entryKind,
        PropertyMutationKind initialMutationKind,
        AvaloniaProperty? avaloniaProperty,
        PropertyInfo? clrProperty,
        FieldInfo? clrField,
        bool isAttached,
        bool isStyleClassChange,
        SourceLocation? sourceLocation,
        object? originalValue,
        BindingPriority? originalPriority,
        bool originallyHadLocalValue,
        bool originalClassPresent,
        object? currentValue,
        bool isCleared,
        bool currentClassPresent,
        DateTimeOffset lastModifiedAt,
        string? rootElementTypeName = null,
        ChangeSourceContext? context = null,
        PropertyExpressionSnapshot? originalExpression = null,
        PropertyExpressionSnapshot? currentExpression = null,
        bool wasOriginalExpressionDetached = false,
        object? dictionaryKey = null,
        bool originallyHadDictionaryKey = true,
        string? resourceOwnerLabel = null,
        ThemeVariant? resourceThemeVariant = null)
    {
        Id = id;
        TargetRef = new WeakReference<object>(target);
        RootTargetRef = new WeakReference<object>(rootTarget);
        TargetDescription = targetDescription;
        RootElementDescription = rootElementDescription;
        RootElementTypeName = string.IsNullOrEmpty(rootElementTypeName) ? rootTarget.GetType().Name : rootElementTypeName;
        Context = context ?? ChangeSourceContext.Empty;
        PropertyPath = propertyPath;
        PropertyName = propertyName;
        EntryKind = entryKind;
        LastMutationKind = initialMutationKind;
        AvaloniaProperty = avaloniaProperty;
        ClrProperty = clrProperty;
        ClrField = clrField;
        IsAttached = isAttached;
        IsStyleClassChange = isStyleClassChange;
        IsSubObjectChange = !ReferenceEquals(target, rootTarget);
        IsResourceDictionaryTarget = target is IResourceDictionary;
        DictionaryKey = dictionaryKey;
        OriginallyHadDictionaryKey = originallyHadDictionaryKey;
        ResourceOwnerLabel = resourceOwnerLabel;
        ResourceThemeVariant = resourceThemeVariant;
        SourceLocation = sourceLocation;
        OriginalValue = originalValue;
        OriginalExpression = originalExpression;
        OriginalPriority = originalPriority;
        OriginallyHadLocalValue = originallyHadLocalValue;
        OriginalClassPresent = originalClassPresent;

        CurrentValue = currentValue;
        _currentExpression = currentExpression;
        _wasOriginalExpressionDetached = wasOriginalExpressionDetached;
        IsCleared = isCleared;
        CurrentClassPresent = currentClassPresent;
        LastModifiedAt = lastModifiedAt;
        Status = ChangeEntryStatus.Pending;
    }

    public Guid Id { get; }

    public WeakReference<object> TargetRef { get; }

    public WeakReference<object> RootTargetRef { get; }

    public string TargetDescription { get; }

    public string RootElementDescription { get; }

    public string RootElementTypeName { get; }

    public ChangeSourceContext Context { get; }

    public string PropertyPath { get; }

    public string PropertyName { get; }

    public PropertyEntryKind EntryKind { get; }

    public PropertyMutationKind LastMutationKind { get; internal set; }

    public AvaloniaProperty? AvaloniaProperty { get; }

    public PropertyInfo? ClrProperty { get; }

    public FieldInfo? ClrField { get; }

    public bool IsAttached { get; }

    public bool IsStyleClassChange { get; }

    public bool IsSubObjectChange { get; }

    public bool IsResourceDictionaryTarget { get; }

    public object? DictionaryKey { get; }

    public bool OriginallyHadDictionaryKey { get; }

    public string? ResourceOwnerLabel { get; }

    public ThemeVariant? ResourceThemeVariant { get; }

    public SourceLocation? SourceLocation { get; }

    public SourceLocation? EffectiveSourceLocation => SourceLocation ?? Context.NearestAncestorSource;

    public bool IsUsingAncestorSource => SourceLocation is null && Context.NearestAncestorSource is not null;

    public object? OriginalValue { get; }

    public PropertyExpressionSnapshot? OriginalExpression { get; }

    public PropertyExpressionSnapshot? CurrentExpression
    {
        get => _currentExpression;
        private set
        {
            if (SetProperty(ref _currentExpression, value))
            {
                RaisePropertyChanged(nameof(IsExpressionChange));
                RaisePropertyChanged(nameof(NewValueSummary));
            }
        }
    }

    public bool WasOriginalExpressionDetached
    {
        get => _wasOriginalExpressionDetached;
        private set
        {
            if (SetProperty(ref _wasOriginalExpressionDetached, value))
            {
                RaisePropertyChanged(nameof(CanRevert));
                RaisePropertyChanged(nameof(RevertDisabledReason));
            }
        }
    }

    public bool IsExpressionChange => OriginalExpression is not null || _currentExpression is not null;

    public BindingPriority? OriginalPriority { get; }

    public bool OriginallyHadLocalValue { get; }

    public bool OriginalClassPresent { get; }

    public object? CurrentValue
    {
        get => _currentValue;
        internal set
        {
            if (SetProperty(ref _currentValue, value))
            {
                RaisePropertyChanged(nameof(NewValueSummary));
            }
        }
    }

    public bool IsCleared
    {
        get => _isCleared;
        internal set
        {
            if (SetProperty(ref _isCleared, value))
            {
                RaisePropertyChanged(nameof(NewValueSummary));
            }
        }
    }

    public bool CurrentClassPresent
    {
        get => _currentClassPresent;
        internal set
        {
            if (SetProperty(ref _currentClassPresent, value))
            {
                RaisePropertyChanged(nameof(OldValueSummary));
                RaisePropertyChanged(nameof(NewValueSummary));
            }
        }
    }

    public DateTimeOffset LastModifiedAt
    {
        get => _lastModifiedAt;
        internal set => SetProperty(ref _lastModifiedAt, value);
    }

    public ChangeEntryStatus Status
    {
        get => _status;
        internal set
        {
            if (SetProperty(ref _status, value))
            {
                IsSelectedForExport = value != ChangeEntryStatus.Applied;
                RaisePropertyChanged(nameof(IsPending));
                RaisePropertyChanged(nameof(IsApplied));
            }
        }
    }

    public bool IsSelectedForExport
    {
        get => _isSelectedForExport;
        set => SetProperty(ref _isSelectedForExport, value);
    }

    internal Action? ApplyStyleClassUpdateSilent(DateTimeOffset timestamp, PropertyMutationKind mutationKind, bool nextClassPresent)
    {
        var classChanged = _currentClassPresent != nextClassPresent;
        var timeChanged = _lastModifiedAt != timestamp;
        var statusChanged = _status != ChangeEntryStatus.Pending;

        LastMutationKind = mutationKind;
        _lastModifiedAt = timestamp;
        _currentClassPresent = nextClassPresent;
        if (statusChanged)
        {
            _status = ChangeEntryStatus.Pending;
            _isSelectedForExport = true;
        }

        if (!classChanged && !timeChanged && !statusChanged)
        {
            return null;
        }

        return () => NotifyStyleClassUpdated(classChanged, timeChanged, statusChanged);
    }

    internal void NotifyStyleClassUpdated() => NotifyStyleClassUpdated(true, true, true);

    private void NotifyStyleClassUpdated(bool classChanged, bool timeChanged, bool statusChanged)
    {
        if (timeChanged)
        {
            RaisePropertyChanged(nameof(LastModifiedAt));
        }

        if (statusChanged)
        {
            NotifyStatusChanged();
        }

        if (classChanged)
        {
            RaisePropertyChanged(nameof(CurrentClassPresent));
            RaisePropertyChanged(nameof(OldValueSummary));
            RaisePropertyChanged(nameof(NewValueSummary));
        }
    }

    internal Action? ApplyValueUpdateSilent(
        DateTimeOffset timestamp,
        PropertyMutationKind mutationKind,
        bool nextIsCleared,
        object? nextValue,
        PropertyExpressionSnapshot? nextExpression = null,
        bool markOriginalDetached = false)
    {
        var valueChanged = !EqualityComparer<object?>.Default.Equals(_currentValue, nextValue);
        var expressionChanged = !Equals(_currentExpression, nextExpression);
        var nextDetached = _wasOriginalExpressionDetached || markOriginalDetached;
        var detachedChanged = _wasOriginalExpressionDetached != nextDetached;
        var clearedChanged = _isCleared != nextIsCleared;
        var timeChanged = _lastModifiedAt != timestamp;
        var statusChanged = _status != ChangeEntryStatus.Pending;

        LastMutationKind = mutationKind;
        _lastModifiedAt = timestamp;
        _isCleared = nextIsCleared;
        _currentValue = nextValue;
        _currentExpression = nextExpression;
        _wasOriginalExpressionDetached = nextDetached;
        if (statusChanged)
        {
            _status = ChangeEntryStatus.Pending;
            _isSelectedForExport = true;
        }

        if (!valueChanged && !expressionChanged && !detachedChanged && !clearedChanged && !timeChanged && !statusChanged)
        {
            return null;
        }

        return () => NotifyValueUpdated(valueChanged, expressionChanged, detachedChanged, clearedChanged, timeChanged, statusChanged);
    }

    internal void NotifyValueUpdated() => NotifyValueUpdated(true, true, true, true, true, true);

    private void NotifyValueUpdated(
        bool valueChanged,
        bool expressionChanged,
        bool detachedChanged,
        bool clearedChanged,
        bool timeChanged,
        bool statusChanged)
    {
        if (timeChanged)
        {
            RaisePropertyChanged(nameof(LastModifiedAt));
        }

        if (statusChanged)
        {
            NotifyStatusChanged();
        }

        if (clearedChanged)
        {
            RaisePropertyChanged(nameof(IsCleared));
        }

        if (valueChanged)
        {
            RaisePropertyChanged(nameof(CurrentValue));
        }

        if (expressionChanged)
        {
            RaisePropertyChanged(nameof(CurrentExpression));
            RaisePropertyChanged(nameof(IsExpressionChange));
        }

        if (detachedChanged)
        {
            RaisePropertyChanged(nameof(WasOriginalExpressionDetached));
            RaisePropertyChanged(nameof(CanRevert));
            RaisePropertyChanged(nameof(RevertDisabledReason));
        }

        if (valueChanged || expressionChanged || clearedChanged)
        {
            RaisePropertyChanged(nameof(NewValueSummary));
        }
    }

    internal bool TrySetStatusSilent(ChangeEntryStatus status)
    {
        if (_status == status)
        {
            return false;
        }

        _status = status;
        _isSelectedForExport = status != ChangeEntryStatus.Applied;
        return true;
    }

    internal void NotifyStatusChanged()
    {
        RaisePropertyChanged(nameof(Status));
        RaisePropertyChanged(nameof(IsSelectedForExport));
        RaisePropertyChanged(nameof(IsPending));
        RaisePropertyChanged(nameof(IsApplied));
    }

    public bool IsPending => Status == ChangeEntryStatus.Pending;

    public bool IsApplied => Status == ChangeEntryStatus.Applied;

    public bool IsTargetAlive => TargetRef.TryGetTarget(out _);

    public string? RevertDisabledReason
    {
        get
        {
            if (!IsTargetAlive)
            {
                return "Target element has been closed or garbage-collected.";
            }

            if (OriginalExpression is { CanReplay: false } origExpr && WasOriginalExpressionDetached)
            {
                return $"Original {origExpr.Kind} cannot be reconstructed after being detached or replaced.";
            }

            return null;
        }
    }

    public bool CanRevert =>
        IsTargetAlive &&
        !(OriginalExpression is { CanReplay: false } && WasOriginalExpressionDetached) &&
        (IsStyleClassChange ||
         AvaloniaProperty is not null ||
         ClrProperty is { CanWrite: true } ||
         ClrField is { IsInitOnly: false, IsLiteral: false } ||
         CanRevertDictionaryTarget());

    private bool CanRevertDictionaryTarget()
    {
        if (EntryKind != PropertyEntryKind.DictionaryEntry ||
            DictionaryKey is null ||
            !TargetRef.TryGetTarget(out var target))
        {
            return false;
        }

        if (target is IResourceDictionary resourceDictionary)
        {
            return !resourceDictionary.IsReadOnly;
        }

        return CollectionAdapterRegistry.TryCreate(target) is { } adapter &&
               (OriginallyHadDictionaryKey
                   ? adapter.Capabilities.HasFlag(CollectionCapabilities.CanReplace)
                   : adapter.Capabilities.HasFlag(CollectionCapabilities.CanRemove));
    }

    public string DisplayPropertyName => IsStyleClassChange ? $".{PropertyName}" : PropertyName;

    public string OldValueSummary => IsStyleClassChange
        ? (OriginalClassPresent ? "present" : "absent")
        : EntryKind == PropertyEntryKind.DictionaryEntry && !OriginallyHadDictionaryKey
            ? "(not defined)"
            : OriginalExpression is { } origExpr
                ? origExpr.Summary
                : PropertyEntry.FormatValueSummary(OriginalValue);

    public string NewValueSummary => IsStyleClassChange
        ? (CurrentClassPresent ? "present" : "absent")
        : IsCleared
            ? "(cleared)"
            : CurrentExpression is { } currExpr
                ? currExpr.Summary
                : PropertyEntry.FormatValueSummary(CurrentValue);
}
