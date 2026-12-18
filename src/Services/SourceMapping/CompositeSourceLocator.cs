namespace ClassicDiagnostics.Avalonia.Services.SourceMapping;

internal sealed class CompositeSourceLocator(IReadOnlyList<ISourceLocator> locators) : ISourceLocator
{
    public SourceLocation? Locate(object target)
    {
        foreach (var locator in locators)
        {
            if (locator.Locate(target) is { } location)
            {
                return location;
            }
        }

        return null;
    }

    public SourceLocation? LocateResource(IResourceDictionary dictionary, object key)
    {
        foreach (var locator in locators)
        {
            if (locator.LocateResource(dictionary, key) is { } location)
            {
                return location;
            }
        }

        return null;
    }
}