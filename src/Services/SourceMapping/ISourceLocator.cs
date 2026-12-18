namespace ClassicDiagnostics.Avalonia.Services.SourceMapping;

internal interface ISourceLocator
{
    SourceLocation? Locate(object target);

    SourceLocation? LocateResource(IResourceDictionary dictionary, object key);
}