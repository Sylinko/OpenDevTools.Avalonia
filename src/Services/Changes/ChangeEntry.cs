using System.Reflection;
using ClassicDiagnostics.Avalonia.Common;
using ClassicDiagnostics.Avalonia.Inspection.Properties;
using ClassicDiagnostics.Avalonia.Services.SourceMapping;

namespace ClassicDiagnostics.Avalonia.Services.Changes;

internal enum ChangeEntryStatus
{
    Pending,
    Applied,
}

internal sealed class ChangeEntry : ObservableObject
{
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
        ChangeSourceContext? context = null)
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
        SourceLocation = sourceLocation;
        OriginalValue = originalValue;
        OriginalPriority = originalPriority;
        OriginallyHadLocalValue = originallyHadLocalValue;
        OriginalClassPresent = originalClassPresent;

        CurrentValue = currentValue;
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

    public SourceLocation? SourceLocation { get; }

    public SourceLocation? EffectiveSourceLocation => SourceLocation ?? Context.NearestAncestorSource;

    public bool IsUsingAncestorSource => SourceLocation is null && Context.NearestAncestorSource is not null;

    public object? OriginalValue { get; }

    public BindingPriority? OriginalPriority { get; }

    public bool OriginallyHadLocalValue { get; }

    public bool OriginalClassPresent { get; }

    public object? CurrentValue
    {
        get;
        internal set
        {
            if (SetProperty(ref field, value))
            {
                RaisePropertyChanged(nameof(NewValueSummary));
            }
        }
    }

    public bool IsCleared
    {
        get;
        internal set
        {
            if (SetProperty(ref field, value))
            {
                RaisePropertyChanged(nameof(NewValueSummary));
            }
        }
    }

    public bool CurrentClassPresent
    {
        get;
        internal set
        {
            if (SetProperty(ref field, value))
            {
                RaisePropertyChanged(nameof(OldValueSummary));
                RaisePropertyChanged(nameof(NewValueSummary));
            }
        }
    }

    public DateTimeOffset LastModifiedAt
    {
        get;
        internal set => SetProperty(ref field, value);
    }

    public ChangeEntryStatus Status
    {
        get;
        internal set
        {
            if (SetProperty(ref field, value))
            {
                IsSelectedForExport = value != ChangeEntryStatus.Applied;
                RaisePropertyChanged(nameof(IsPending));
                RaisePropertyChanged(nameof(IsApplied));
            }
        }
    }

    public bool IsSelectedForExport
    {
        get;
        set => SetProperty(ref field, value);
    } = true;

    public bool IsPending => Status == ChangeEntryStatus.Pending;

    public bool IsApplied => Status == ChangeEntryStatus.Applied;

    public bool IsTargetAlive => TargetRef.TryGetTarget(out _);

    public bool CanRevert =>
        IsTargetAlive &&
        (IsStyleClassChange ||
         AvaloniaProperty is not null ||
         ClrProperty is { CanWrite: true } ||
         ClrField is { IsInitOnly: false, IsLiteral: false });

    public string DisplayPropertyName => IsStyleClassChange ? $".{PropertyName}" : PropertyName;

    public string OldValueSummary => IsStyleClassChange
        ? (OriginalClassPresent ? "present" : "absent")
        : PropertyEntry.FormatValueSummary(OriginalValue);

    public string NewValueSummary => IsStyleClassChange
        ? (CurrentClassPresent ? "present" : "absent")
        : IsCleared
            ? "(cleared)"
            : PropertyEntry.FormatValueSummary(CurrentValue);
}
