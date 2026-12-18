using Avalonia.Markup.Xaml.Diagnostics;

namespace ClassicDiagnostics.Avalonia.Services.SourceMapping;

internal sealed class XamlSourceInfoLocator : ISourceLocator
{
    public SourceLocation? Locate(object target)
    {
        var info = XamlSourceInfo.GetXamlSourceInfo(target);
        return Convert(info);
    }

    public SourceLocation? LocateResource(IResourceDictionary dictionary, object key)
    {
        var info = XamlSourceInfo.GetXamlSourceInfo(dictionary, key);
        return Convert(info);
    }

    private static SourceLocation? Convert(XamlSourceInfo? info)
    {
        if (info is null)
        {
            return null;
        }

        var filePath = info.SourceUri is { IsFile: true } uri ? uri.LocalPath : null;
        var originKind = !string.IsNullOrEmpty(filePath) && File.Exists(filePath)
            ? SourceOriginKind.Xaml
            : SourceOriginKind.External;

        return new SourceLocation(
            filePath,
            info.SourceUri,
            info.LineNumber,
            info.LinePosition,
            originKind);
    }
}