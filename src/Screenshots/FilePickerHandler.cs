using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using OpenDevTools.Avalonia.Internals;

namespace OpenDevTools.Avalonia.Screenshots;

/// <summary>
/// Prompts the user with a file save dialog to store a control screenshot as PNG.
/// </summary>
public sealed class FilePickerHandler : BaseRenderToStreamHandler
{
    private readonly string? _screenshotRoot;
    private readonly string _title;

    /// <summary>
    /// Initializes a new instance of the <see cref="FilePickerHandler"/> class.
    /// </summary>
    public FilePickerHandler() : this(null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="FilePickerHandler"/> class with a dialog title and optional folder.
    /// </summary>
    /// <param name="title">The save file picker dialog title.</param>
    /// <param name="screenshotRoot">An optional initial folder path.</param>
    public FilePickerHandler(string? title, string? screenshotRoot = null)
    {
        _title = title ?? "Save Screenshot to ...";
        _screenshotRoot = screenshotRoot;
    }

    /// <inheritdoc />
    protected override async Task<Stream?> GetStream(Control control)
    {
        var storageProvider = GetTopLevel(control).StorageProvider;

        IStorageFolder? defaultFolder = null;
        try
        {
            if (!string.IsNullOrEmpty(_screenshotRoot))
            {
                try
                {
                    defaultFolder = await storageProvider.TryGetFolderFromPathAsync(_screenshotRoot);
                }
                catch
                {
                    // Fall back to the Pictures folder when the configured root path is invalid.
                }
            }

            defaultFolder ??= await storageProvider.TryGetWellKnownFolderAsync(WellKnownFolder.Pictures);

            using var result = await storageProvider.SaveFilePickerAsync(
                new FilePickerSaveOptions
                {
                    SuggestedStartLocation = defaultFolder,
                    SuggestedFileName = ScreenshotClipboardHelper.BuildSuggestedFileName(control),
                    Title = _title,
                    FileTypeChoices = [FilePickerFileTypes.ImagePng],
                    DefaultExtension = ".png",
                });

            return result is null ? null : await result.OpenWriteAsync();
        }
        finally
        {
            defaultFolder?.Dispose();
        }
    }

    private static TopLevel GetTopLevel(Control control)
    {
        TopLevel? devToolsTopLevel = null;
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            devToolsTopLevel = desktop.Windows.FirstOrDefault(window => window is IDevToolsRoot);
        }

        return devToolsTopLevel
            ?? TopLevel.GetTopLevel(control)
            ?? throw new InvalidOperationException("No TopLevel is available for screenshot saving.");
    }
}