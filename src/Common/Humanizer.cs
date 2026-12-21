using System.Globalization;
using System.Numerics;

namespace OpenDevTools.Avalonia.Common;

internal static class Humanizer
{
    private static readonly string[] ByteUnits = ["B", "KiB", "MiB", "GiB", "TiB"];

    public static string HumanizeBytes(long bytes)
    {
        var len = (double)bytes;
        var order = 0;
        while (len >= 1024 && order < ByteUnits.Length - 1)
        {
            order++;
            len /= 1024;
        }

        return $"{len.ToString("0.##", CultureInfo.InvariantCulture)} {ByteUnits[order]}";
    }

    public static string HumanizeNumber<T>(T number, string format = "N0", CultureInfo? cultureInfo = null) where T : INumber<T>
    {
        var culture = cultureInfo ?? CultureInfo.InvariantCulture;
        T baseNumber;
        var abs = T.Abs(number);
        if (abs >= (baseNumber = T.CreateTruncating(1_000_000_000)))
        {
            return $"{(number / baseNumber).ToString(format, culture)}B";
        }

        if (abs >= (baseNumber = T.CreateTruncating(1_000_000)))
        {
            return $"{(number / baseNumber).ToString(format, culture)}M";
        }

        if (abs >= (baseNumber = T.CreateTruncating(1_000)))
        {
            return $"{(number / baseNumber).ToString(format, culture)}K";
        }

        return number.ToString(format, culture);
    }
}