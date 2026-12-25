using System.Numerics;

namespace OpenDevTools.Avalonia.Common;

internal static class Humanizer
{
    private static readonly string[] BinaryByteUnits = ["B", "KiB", "MiB", "GiB", "TiB"];
    private static readonly string[] DecimalByteUnits = ["B", "KB", "MB", "GB", "TB"];

    public static string HumanizeBytes(long bytes, bool binaryUnits = true)
    {
        var units = binaryUnits ? BinaryByteUnits : DecimalByteUnits;
        var divisor = binaryUnits ? 1024.0 : 1000.0;
        var len = (double)Math.Max(0L, bytes);
        var order = 0;
        while (len >= divisor && order < units.Length - 1)
        {
            order++;
            len /= divisor;
        }

        return $"{len.ToString("0.##", CultureInfo.InvariantCulture)} {units[order]}";
    }

    public static string HumanizeNumber<T>(T number, string format = "0.#", CultureInfo? cultureInfo = null) where T : INumber<T>
    {
        var culture = cultureInfo ?? CultureInfo.InvariantCulture;
        var value = double.CreateTruncating(number);
        var abs = Math.Abs(value);
        if (abs >= 1_000_000_000.0)
        {
            return $"{(value / 1_000_000_000.0).ToString(format, culture)}B";
        }

        if (abs >= 1_000_000.0)
        {
            return $"{(value / 1_000_000.0).ToString(format, culture)}M";
        }

        if (abs >= 1_000.0)
        {
            return $"{(value / 1_000.0).ToString(format, culture)}K";
        }

        return number.ToString(format, culture);
    }

    public static string HumanizeDuration(TimeSpan duration)
    {
        var totalMs = duration.TotalMilliseconds;
        if (totalMs >= 1.0)
        {
            return $"{totalMs.ToString("0.00", CultureInfo.InvariantCulture)} ms";
        }

        return $"{duration.TotalMicroseconds.ToString("0.#", CultureInfo.InvariantCulture)} μs";
    }

    public static string HumanizeOffset(TimeSpan offset, bool compact = false)
    {
        var ms = offset.TotalMilliseconds;
        if (ms < 0.05)
        {
            return compact ? "0ms" : "0.0ms";
        }

        if (ms >= 10_000.0)
        {
            return compact
                ? $"+{(ms / 1000.0).ToString("0.00", CultureInfo.InvariantCulture)}s"
                : $"+{(ms / 1000.0).ToString("0.0", CultureInfo.InvariantCulture)}s";
        }

        if (ms >= 1000.0)
        {
            return $"+{(ms / 1000.0).ToString("0.00", CultureInfo.InvariantCulture)}s";
        }

        if (compact)
        {
            return ms < 10.0 && Math.Abs(ms - Math.Round(ms)) >= 0.05
                ? $"+{ms.ToString("0.0", CultureInfo.InvariantCulture)}ms"
                : $"+{ms.ToString("0", CultureInfo.InvariantCulture)}ms";
        }

        return $"+{ms.ToString("0.0", CultureInfo.InvariantCulture)}ms";
    }

    public static string HumanizeElapsed(TimeSpan elapsed)
    {
        if (elapsed.TotalSeconds < 5)
        {
            return "just now";
        }

        if (elapsed.TotalSeconds < 60)
        {
            var seconds = (int)Math.Floor(elapsed.TotalSeconds);
            return $"{seconds.ToString(CultureInfo.InvariantCulture)} seconds ago";
        }

        if (elapsed.TotalMinutes < 60)
        {
            var minutes = (int)Math.Floor(elapsed.TotalMinutes);
            return minutes == 1 ? "1 minute ago" : $"{minutes.ToString(CultureInfo.InvariantCulture)} minutes ago";
        }

        if (elapsed.TotalHours < 24)
        {
            var hours = (int)Math.Floor(elapsed.TotalHours);
            return hours == 1 ? "1 hour ago" : $"{hours.ToString(CultureInfo.InvariantCulture)} hours ago";
        }

        var days = (int)Math.Floor(elapsed.TotalDays);
        return days == 1 ? "1 day ago" : $"{days.ToString(CultureInfo.InvariantCulture)} days ago";
    }
}