using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Markup.Xaml.Diagnostics;
using ClassicDiagnostics.Avalonia.Internals;
using ClassicDiagnostics.Avalonia.Services.SourceMapping;

namespace ClassicDiagnostics.Avalonia.Tests.Services;

[TestFixture]
public class XamlSourceInfoLocatorTests
{
    [Test]
    public void Locate_WhenXamlSourceInfoAttached_ReturnsXamlLocation()
    {
        var tempFile = Path.GetTempFileName();
        try
        {
            var button = new Button();
            XamlSourceInfo.SetXamlSourceInfo(button, new XamlSourceInfo(42, 8, tempFile));

            var locator = new CompositeSourceLocator([new XamlSourceInfoLocator()]);
            var location = locator.Locate(button);

            Assert.That(location, Is.Not.Null);
            if (location is null)
            {
                return;
            }

            Assert.That(location.FilePath, Is.EqualTo(tempFile));
            Assert.That(location.LineNumber, Is.EqualTo(42));
            Assert.That(location.LinePosition, Is.EqualTo(8));
            Assert.That(location.OriginKind, Is.EqualTo(SourceOriginKind.Xaml));
            Assert.That(location.IsLocalFile, Is.True);
        }
        finally
        {
            File.Delete(tempFile);
        }
    }

    [Test]
    public void LocateResource_WhenKeyedSourceInfoAttached_ReturnsXamlLocation()
    {
        var tempFile = Path.GetTempFileName();
        try
        {
            var dictionary = new ResourceDictionary();
            XamlSourceInfo.SetXamlSourceInfo(dictionary, "PrimaryBrush", new XamlSourceInfo(15, 6, tempFile));

            var locator = new XamlSourceInfoLocator();
            var location = locator.LocateResource(dictionary, "PrimaryBrush");

            Assert.That(location, Is.Not.Null);
            if (location is null)
            {
                return;
            }

            Assert.That(location.LineNumber, Is.EqualTo(15));
            Assert.That(location.LinePosition, Is.EqualTo(6));
            Assert.That(location.OriginKind, Is.EqualTo(SourceOriginKind.Xaml));
        }
        finally
        {
            File.Delete(tempFile);
        }
    }

    [Test]
    public void Locate_WhenNoSourceInfo_ReturnsNull()
    {
        var locator = new XamlSourceInfoLocator();
        var location = locator.Locate(new Border());

        Assert.That(location, Is.Null);
    }

    [Test]
    public void MatchesKeyGesture_WhenModifierOnlyCtrlShift_MatchesLeftModifierKeys()
    {
        var gesture = new HotKeyConfiguration().InspectHoveredControl;

        var matched = AvaloniaInternals.MatchesKeyGesture(
            gesture,
            Key.LeftShift,
            RawInputModifiers.Control);

        Assert.That(matched, Is.True);
    }
}