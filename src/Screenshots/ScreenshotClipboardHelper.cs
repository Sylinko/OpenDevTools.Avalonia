using System.Diagnostics;
using Avalonia.Input.Platform;
using Avalonia.Media.Imaging;

namespace OpenDevTools.Avalonia.Screenshots;

/// <summary>
/// Helpers for rendering control screenshots to PNG bytes, clipboard bitmaps, and temporary files.
/// </summary>
internal static class ScreenshotClipboardHelper
{
    private const int MaxScreenshotDimension = 16384;

    public static string BuildSuggestedFileName(Control control)
    {
        var typeName = SanitizeFileNameSegment(control.GetType().Name);
        var namePart = !string.IsNullOrWhiteSpace(control.Name)
            ? $"_{SanitizeFileNameSegment(control.Name)}"
            : string.Empty;
        var timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
        return $"{typeName}{namePart}_{timestamp}.png";
    }

    public static byte[]? RenderControlToPngBytes(Control control)
    {
        ArgumentNullException.ThrowIfNull(control);

        var width = control.Bounds.Width;
        var height = control.Bounds.Height;
        if (!double.IsFinite(width) || !double.IsFinite(height) || width <= 0 || height <= 0)
        {
            return null;
        }

        var scaling = TopLevel.GetTopLevel(control)?.RenderScaling ?? 1.0;
        if (!double.IsFinite(scaling) || scaling <= 0)
        {
            scaling = 1.0;
        }

        var pixelWidth = (int)Math.Clamp(Math.Ceiling(width * scaling), 1.0, MaxScreenshotDimension);
        var pixelHeight = (int)Math.Clamp(Math.Ceiling(height * scaling), 1.0, MaxScreenshotDimension);
        var dpi = new Vector(96.0 * scaling, 96.0 * scaling);

        using var buffer = new MemoryStream();
        using (var bitmap = new RenderTargetBitmap(new PixelSize(pixelWidth, pixelHeight), dpi))
        {
            bitmap.Render(control);
            bitmap.Save(buffer);
        }

        return buffer.ToArray();
    }

    public static async Task<bool> CopyControlScreenshotAsync(Control control, IClipboard? clipboard)
    {
        if (clipboard is null)
        {
            return false;
        }

        var pngBytes = RenderControlToPngBytes(control);
        if (pngBytes is null || pngBytes.Length == 0)
        {
            return false;
        }

        try
        {
            using var stream = new MemoryStream(pngBytes, writable: false);
            using var bitmap = new Bitmap(stream);
            await clipboard.SetBitmapAsync(bitmap);
            return true;
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"[OpenDevTools.Avalonia] Failed to copy screenshot to clipboard: {ex.Message}");
            return false;
        }
    }

    public static async Task<string?> SaveScreenshotToTempFileAsync(Control control)
    {
        var pngBytes = RenderControlToPngBytes(control);
        if (pngBytes is null || pngBytes.Length == 0)
        {
            return null;
        }

        try
        {
            var dir = Path.Combine(Path.GetTempPath(), "OpenDevTools.Avalonia");
            Directory.CreateDirectory(dir);
            var filePath = Path.Combine(dir, BuildSuggestedFileName(control));
            await File.WriteAllBytesAsync(filePath, pngBytes);
            return filePath;
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"[OpenDevTools.Avalonia] Failed to save screenshot to temp file: {ex.Message}");
            return null;
        }
    }

    private static string SanitizeFileNameSegment(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = value.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            if (Array.IndexOf(invalid, chars[i]) >= 0)
            {
                chars[i] = '_';
            }
        }

        return new string(chars);
    }
}
