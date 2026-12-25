using OpenDevTools.Avalonia.Common;

namespace OpenDevTools.Avalonia.Tests.Common;

[TestFixture]
public class HumanizerAndUtilitiesTests
{
    [Test]
    public void HumanizeNumber_FormatsIntegersWithoutIntegerDivisionTruncation()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Humanizer.HumanizeNumber(0), Is.EqualTo("0"));
            Assert.That(Humanizer.HumanizeNumber(999), Is.EqualTo("999"));
            Assert.That(Humanizer.HumanizeNumber(1500), Is.EqualTo("1.5K"));
            Assert.That(Humanizer.HumanizeNumber(1999), Is.EqualTo("2K"));
            Assert.That(Humanizer.HumanizeNumber(10_000), Is.EqualTo("10K"));
            Assert.That(Humanizer.HumanizeNumber(1_250_000L), Is.EqualTo("1.3M"));
            Assert.That(Humanizer.HumanizeNumber(2_500_000_000L), Is.EqualTo("2.5B"));
            Assert.That(Humanizer.HumanizeNumber(-1500), Is.EqualTo("-1.5K"));
        });
    }

    [Test]
    public void HumanizeBytes_ClampsNegativeAndSupportsBinaryAndDecimalUnits()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Humanizer.HumanizeBytes(-512), Is.EqualTo("0 B"));
            Assert.That(Humanizer.HumanizeBytes(0), Is.EqualTo("0 B"));
            Assert.That(Humanizer.HumanizeBytes(1536), Is.EqualTo("1.5 KiB"));
            Assert.That(Humanizer.HumanizeBytes(2 * 1024 * 1024), Is.EqualTo("2 MiB"));
            Assert.That(Humanizer.HumanizeBytes(1500, binaryUnits: false), Is.EqualTo("1.5 KB"));
        });
    }

    [Test]
    public void HumanizeDuration_UsesMicrosecondsUnderOneMillisecond()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Humanizer.HumanizeDuration(TimeSpan.FromMicroseconds(123.4)), Is.EqualTo("123.4 μs"));
            Assert.That(Humanizer.HumanizeDuration(TimeSpan.FromMilliseconds(1.5)), Is.EqualTo("1.50 ms"));
        });
    }

    [Test]
    public void HumanizeOffset_FormatsStandardAndCompactModes()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Humanizer.HumanizeOffset(TimeSpan.Zero), Is.EqualTo("0.0ms"));
            Assert.That(Humanizer.HumanizeOffset(TimeSpan.FromMilliseconds(12.34)), Is.EqualTo("+12.3ms"));
            Assert.That(Humanizer.HumanizeOffset(TimeSpan.FromMilliseconds(1234)), Is.EqualTo("+1.23s"));
            Assert.That(Humanizer.HumanizeOffset(TimeSpan.FromSeconds(12.34)), Is.EqualTo("+12.3s"));
            Assert.That(Humanizer.HumanizeOffset(TimeSpan.Zero, compact: true), Is.EqualTo("0ms"));
            Assert.That(Humanizer.HumanizeOffset(TimeSpan.FromMilliseconds(3.2), compact: true), Is.EqualTo("+3.2ms"));
            Assert.That(Humanizer.HumanizeOffset(TimeSpan.FromMilliseconds(42.6), compact: true), Is.EqualTo("+43ms"));
            Assert.That(Humanizer.HumanizeOffset(TimeSpan.FromMilliseconds(1234), compact: true), Is.EqualTo("+1.23s"));
        });
    }

    [Test]
    public void HumanizeElapsed_FormatsRelativeTimeRanges()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Humanizer.HumanizeElapsed(TimeSpan.FromSeconds(2)), Is.EqualTo("just now"));
            Assert.That(Humanizer.HumanizeElapsed(TimeSpan.FromSeconds(12)), Is.EqualTo("12 seconds ago"));
            Assert.That(Humanizer.HumanizeElapsed(TimeSpan.FromMinutes(1)), Is.EqualTo("1 minute ago"));
            Assert.That(Humanizer.HumanizeElapsed(TimeSpan.FromMinutes(5)), Is.EqualTo("5 minutes ago"));
            Assert.That(Humanizer.HumanizeElapsed(TimeSpan.FromHours(1)), Is.EqualTo("1 hour ago"));
            Assert.That(Humanizer.HumanizeElapsed(TimeSpan.FromHours(3)), Is.EqualTo("3 hours ago"));
            Assert.That(Humanizer.HumanizeElapsed(TimeSpan.FromDays(1)), Is.EqualTo("1 day ago"));
            Assert.That(Humanizer.HumanizeElapsed(TimeSpan.FromDays(4)), Is.EqualTo("4 days ago"));
        });
    }

    [Test]
    public void DoubleExtensions_FiniteOrDefaultAndFiniteClamp_HandleNonFiniteValues()
    {
        Assert.Multiple(() =>
        {
            Assert.That(double.NaN.FiniteOrDefault(42.0), Is.EqualTo(42.0));
            Assert.That(double.PositiveInfinity.FiniteOrDefault(7.0), Is.EqualTo(7.0));
            Assert.That(12.5.FiniteOrDefault(7.0), Is.EqualTo(12.5));
            Assert.That(double.NaN.FiniteClamp(50.0, 10.0, 100.0), Is.EqualTo(50.0));
            Assert.That(double.NegativeInfinity.FiniteClamp(200.0, 10.0, 100.0), Is.EqualTo(100.0));
            Assert.That(5.0.FiniteClamp(50.0, 10.0, 100.0), Is.EqualTo(10.0));
        });
    }

    [Test]
    public void TruncateUtf16_DoesNotSplitSurrogatePairs()
    {
        const string input = "A😀B"; // A(0), high(1), low(2), B(3)
        Assert.Multiple(() =>
        {
            Assert.That(input.TruncateUtf16(4), Is.EqualTo("A😀B"));
            Assert.That(input.TruncateUtf16(2), Is.EqualTo("A"));
            Assert.That(input.TruncateUtf16(3), Is.EqualTo("A😀"));
            Assert.That(input.TruncateUtf16(0), Is.Empty);
        });
    }
}
