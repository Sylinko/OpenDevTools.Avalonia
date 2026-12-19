using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml.Diagnostics;
using ClassicDiagnostics.Avalonia.Services.SourceMapping;

namespace ClassicDiagnostics.Avalonia.Tests.Services;

[TestFixture]
public class PdbTypeSourceLocatorTests
{
    [Test]
    public void Locate_ResolvesUserDefinedCSharpControlAndSkipsFrameworkTypes()
    {
        var locator = new PdbTypeSourceLocator();
        var customControl = new SampleCodeBehindControl();
        var customLocation = locator.Locate(customControl);
        var frameworkLocation = locator.Locate(new Border());

        Assert.Multiple(() =>
        {
            Assert.That(customLocation, Is.Not.Null);
            Assert.That(customLocation?.OriginKind, Is.EqualTo(SourceOriginKind.CSharp));
            Assert.That(customLocation?.IsLocalFile, Is.True);
            Assert.That(customLocation?.FileName, Is.EqualTo("PdbTypeSourceLocatorTests.cs"));
            Assert.That(customLocation?.LineNumber, Is.GreaterThan(0));
            Assert.That(frameworkLocation, Is.Null);
        });

        var snippet = new SourceSnippetReader().ReadSnippet(customLocation, contextLines: 3);
        Assert.Multiple(() =>
        {
            Assert.That(snippet, Is.Not.Null);
            Assert.That(snippet?.TargetStartTagText, Is.Null);
            Assert.That(snippet?.Lines.Any(l => l.IsTargetLine), Is.True);
        });
    }

    [Test]
    public void CompositeLocator_PrefersXamlSourceInfoOverPdbFallback()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"cd_pdb_pref_{Guid.NewGuid():N}.axaml");
        File.WriteAllText(tempFile, "<Border />");
        try
        {
            var customControl = new SampleCodeBehindControl();
            XamlSourceInfo.SetXamlSourceInfo(customControl, new XamlSourceInfo(1, 1, tempFile));

            var composite = new CompositeSourceLocator([new XamlSourceInfoLocator(), new PdbTypeSourceLocator()]);
            var resolved = composite.Locate(customControl);

            Assert.Multiple(() =>
            {
                Assert.That(resolved, Is.Not.Null);
                Assert.That(resolved?.OriginKind, Is.EqualTo(SourceOriginKind.Xaml));
                Assert.That(resolved?.FilePath, Is.EqualTo(tempFile));
            });
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    private sealed class SampleCodeBehindControl : Border
    {
        public SampleCodeBehindControl()
        {
            Padding = new Thickness(4);
        }
    }
}
