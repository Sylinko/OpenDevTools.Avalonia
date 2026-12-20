using System.Runtime.CompilerServices;
using System.Text;
using ClassicDiagnostics.Avalonia.Services.SourceMapping;

namespace ClassicDiagnostics.Avalonia.Services.Events;

internal sealed class TrackedElementRef
{
    private const int MaxDescriptionLength = 80;
    private const int MaxClassesInDescription = 2;
    private static readonly ConditionalWeakTable<object, TrackedElementRef> Pool = new();

    private readonly WeakReference<object> _weakTarget;
    private bool _hasAttemptedSourceLookup;
    private SourceLocation? _lastKnownSourceLocation;

    private TrackedElementRef(object target)
    {
        _weakTarget = new WeakReference<object>(target);
        TypeName = target.GetType().Name;
        IdentityHashCode = RuntimeHelpers.GetHashCode(target);
        ElementName = ExtractElementName(target);
        LastKnownDescription = BuildDescription(target, TypeName, ElementName);
    }

    public string TypeName { get; }

    public string? ElementName { get; private set; }

    public string LastKnownDescription { get; private set; }

    public int IdentityHashCode { get; }

    public bool IsAlive => _weakTarget.TryGetTarget(out _);

    public SourceLocation? LastKnownSourceLocation => _lastKnownSourceLocation;

    public string DisplayNameWithLiveness => IsAlive ? LastKnownDescription : $"{LastKnownDescription} (detached)";

    public static TrackedElementRef GetOrCreate(object target)
    {
        var tracked = Pool.GetValue(target, static obj => new TrackedElementRef(obj));
        var currentName = ExtractElementName(target);
        if (!string.Equals(tracked.ElementName, currentName, StringComparison.Ordinal))
        {
            tracked.ElementName = currentName;
            tracked.LastKnownDescription = BuildDescription(target, tracked.TypeName, currentName);
        }

        return tracked;
    }

    public object? TryGetTarget()
    {
        return _weakTarget.TryGetTarget(out var target) ? target : null;
    }

    public bool Matches(object candidate)
    {
        return _weakTarget.TryGetTarget(out var target) && ReferenceEquals(target, candidate);
    }

    public SourceLocation? ResolveSourceLocation(ISourceLocator? sourceLocator)
    {
        if (sourceLocator is null || _hasAttemptedSourceLookup)
        {
            return _lastKnownSourceLocation;
        }

        if (!_weakTarget.TryGetTarget(out var target))
        {
            return _lastKnownSourceLocation;
        }

        _hasAttemptedSourceLookup = true;
        try
        {
            _lastKnownSourceLocation = sourceLocator.Locate(target);
        }
        catch
        {
            _lastKnownSourceLocation = null;
        }

        return _lastKnownSourceLocation;
    }

    public override string ToString()
    {
        return DisplayNameWithLiveness;
    }

    private static string? ExtractElementName(object target)
    {
        if (target is StyledElement styledElement && !string.IsNullOrEmpty(styledElement.Name))
        {
            return styledElement.Name;
        }

        return null;
    }

    private static string BuildDescription(object target, string typeName, string? elementName)
    {
        var builder = new StringBuilder(typeName.Length + 24);
        builder.Append(typeName);

        if (!string.IsNullOrEmpty(elementName))
        {
            builder.Append('#');
            builder.Append(elementName);
        }

        if (target is StyledElement styledElement)
        {
            var addedClasses = 0;
            foreach (var className in styledElement.Classes)
            {
                if (className.StartsWith(':'))
                {
                    continue;
                }

                builder.Append('.');
                builder.Append(className);
                addedClasses++;
                if (addedClasses >= MaxClassesInDescription)
                {
                    break;
                }
            }
        }

        if (builder.Length > MaxDescriptionLength)
        {
            builder.Length = MaxDescriptionLength - 1;
            builder.Append('…');
        }

        return builder.ToString();
    }
}
