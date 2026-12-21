namespace OpenDevTools.Avalonia.Views.Console;

internal sealed class ConsoleTimestampTip
{
    public ConsoleTimestampTip(DateTimeOffset timestamp)
    {
        Timestamp = timestamp.ToUniversalTime();
        IsoText = Timestamp.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
        UtcText = Timestamp.ToString("dd MMM yyyy HH:mm:ss.fff", CultureInfo.InvariantCulture);
        LocalText = Timestamp.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture);
    }

    public DateTimeOffset Timestamp { get; }

    public string UtcText { get; }

    public string LocalText { get; }

    public string IsoText { get; }

    public string RelativeTimeText => FormatRelative(DateTimeOffset.UtcNow - Timestamp);

    private static string FormatRelative(TimeSpan elapsed)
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
