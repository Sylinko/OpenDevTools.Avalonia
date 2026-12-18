using Avalonia.Media.Imaging;

namespace ClassicDiagnostics.Avalonia.Screenshots;

/// <summary>
/// Base class for screenshot handlers that render a control to a PNG stream.
/// </summary>
public abstract class BaseRenderToStreamHandler : IScreenshotHandler
{
    /// <inheritdoc />
    public async Task Take(Control control)
    {
        if (control.Bounds.Width <= 0 || control.Bounds.Height <= 0)
        {
            return;
        }

        await using var output = await GetStream(control);
        if (output is null)
        {
            return;
        }

        var scaling = TopLevel.GetTopLevel(control)?.RenderScaling ?? 1.0;
        var pixelWidth = Math.Max(1, (int)Math.Ceiling(control.Bounds.Width * scaling));
        var pixelHeight = Math.Max(1, (int)Math.Ceiling(control.Bounds.Height * scaling));
        var dpi = new Vector(96.0 * scaling, 96.0 * scaling);

        using var bitmap = new RenderTargetBitmap(new PixelSize(pixelWidth, pixelHeight), dpi);
        bitmap.Render(control);
        bitmap.Save(output);
        await output.FlushAsync();
    }

    /// <summary>
    /// Opens a writable destination stream for the rendered screenshot.
    /// </summary>
    /// <param name="control">The control being captured.</param>
    /// <returns>A destination stream, or <see langword="null"/> if cancelled.</returns>
    protected abstract Task<Stream?> GetStream(Control control);
}