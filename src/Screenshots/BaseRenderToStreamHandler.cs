using Avalonia.Media.Imaging;

namespace OpenDevTools.Avalonia.Screenshots;

/// <summary>
/// Base class for screenshot handlers that render a control to a PNG stream.
/// </summary>
public abstract class BaseRenderToStreamHandler : IScreenshotHandler
{
    private const int MaxScreenshotDimension = 16384;

    /// <inheritdoc />
    public async Task Take(Control control)
    {
        ArgumentNullException.ThrowIfNull(control);

        var width = control.Bounds.Width;
        var height = control.Bounds.Height;
        if (!double.IsFinite(width) || !double.IsFinite(height) || width <= 0 || height <= 0)
        {
            return;
        }

        var scaling = TopLevel.GetTopLevel(control)?.RenderScaling ?? 1.0;
        if (!double.IsFinite(scaling) || scaling <= 0)
        {
            scaling = 1.0;
        }

        var pixelWidth = Math.Clamp((int)Math.Ceiling(width * scaling), 1, MaxScreenshotDimension);
        var pixelHeight = Math.Clamp((int)Math.Ceiling(height * scaling), 1, MaxScreenshotDimension);
        var dpi = new Vector(96.0 * scaling, 96.0 * scaling);

        using var buffer = new MemoryStream();
        using (var bitmap = new RenderTargetBitmap(new PixelSize(pixelWidth, pixelHeight), dpi))
        {
            bitmap.Render(control);
            bitmap.Save(buffer);
        }

        buffer.Position = 0;

        await using var output = await GetStream(control);
        if (output is null)
        {
            return;
        }

        await buffer.CopyToAsync(output);
        await output.FlushAsync();
    }

    /// <summary>
    /// Opens a writable destination stream for the rendered screenshot.
    /// </summary>
    /// <param name="control">The control being captured.</param>
    /// <returns>A destination stream, or <see langword="null"/> if cancelled.</returns>
    protected abstract Task<Stream?> GetStream(Control control);
}