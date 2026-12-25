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

    public string RelativeTimeText => Humanizer.HumanizeElapsed(DateTimeOffset.UtcNow - Timestamp);
}
