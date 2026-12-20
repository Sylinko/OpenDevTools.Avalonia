using System.Text;
using OpenDevTools.Avalonia.Services.SourceMapping;

namespace OpenDevTools.Avalonia.Tests.Services;

[TestFixture]
public class SourceSnippetReaderTests
{
    private readonly SourceSnippetReader _reader = new();

    [Test]
    public void ReadSnippetAndPeekAttribute_HandleSingleLineMultiLineQuotesAndEscapes()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"cd_snippet_{Guid.NewGuid():N}.axaml");
        try
        {
            const string content = """
                <UserControl xmlns="https://github.com/avaloniaui">
                  <StackPanel Spacing="8">
                    <Border x:Name="Card"
                            Padding="12,8"
                            Background="{DynamicResource CardBg}"
                            Tag="a > b"
                            Classes="card elevated">
                      <TextBlock Text="{Binding Title}" ToolTip.Tip="{}{not a markup}" />
                    </Border>
                  </StackPanel>
                </UserControl>
                """;
            File.WriteAllText(tempFile, content);

            var borderLoc = new SourceLocation(tempFile, new Uri(tempFile), 3, 5, SourceOriginKind.Xaml);
            var snippet = _reader.ReadSnippet(borderLoc, contextLines: 2);

            Assert.That(snippet, Is.Not.Null);
            if (snippet is null)
            {
                return;
            }

            Assert.Multiple(() =>
            {
                Assert.That(snippet.StartLineNumber, Is.EqualTo(1));
                Assert.That(snippet.EndLineNumber, Is.EqualTo(5));
                Assert.That(snippet.Lines.Single(l => l.IsTargetLine).LineNumber, Is.EqualTo(3));
                Assert.That(snippet.TargetStartTagText, Does.StartWith("<Border x:Name=\"Card\""));
                Assert.That(snippet.TargetStartTagText, Does.Contain("Tag=\"a > b\""));
                Assert.That(snippet.TargetStartTagText, Does.EndWith("Classes=\"card elevated\">"));
            });

            var bgPeek = _reader.PeekAttribute(snippet.TargetStartTagText, "Background");
            var padPeek = _reader.PeekAttribute(snippet.TargetStartTagText, "Padding");
            Assert.Multiple(() =>
            {
                Assert.That(bgPeek?.IsMarkupExtension, Is.True);
                Assert.That(bgPeek?.RawValue, Is.EqualTo("{DynamicResource CardBg}"));
                Assert.That(padPeek?.IsMarkupExtension, Is.False);
                Assert.That(padPeek?.RawValue, Is.EqualTo("12,8"));
            });

            var textBlockLoc = new SourceLocation(tempFile, new Uri(tempFile), 8, 7, SourceOriginKind.Xaml);
            var tbSnippet = _reader.ReadSnippet(textBlockLoc, contextLines: 0);
            var textPeek = _reader.PeekAttribute(tbSnippet?.TargetStartTagText, "Text");
            var tipPeek = _reader.PeekAttribute(tbSnippet?.TargetStartTagText, "ToolTip.Tip");

            Assert.Multiple(() =>
            {
                Assert.That(tbSnippet?.Lines.Count, Is.EqualTo(1));
                Assert.That(textPeek?.IsMarkupExtension, Is.True);
                Assert.That(textPeek?.RawValue, Is.EqualTo("{Binding Title}"));
                Assert.That(tipPeek?.IsMarkupExtension, Is.False);
                Assert.That(tipPeek?.RawValue, Is.EqualTo("{}{not a markup}"));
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

    [Test]
    public void ReadSnippet_ReturnsNullForMissingFileOrOutOfRangeLine()
    {
        var missingFile = Path.Combine(Path.GetTempPath(), $"cd_missing_{Guid.NewGuid():N}.axaml");
        var missingLoc = new SourceLocation(missingFile, null, 1, 1, SourceOriginKind.Xaml);
        Assert.That(_reader.ReadSnippet(missingLoc), Is.Null);

        var tempFile = Path.Combine(Path.GetTempPath(), $"cd_range_{Guid.NewGuid():N}.axaml");
        try
        {
            File.WriteAllText(tempFile, "<Border />");
            var outOfRange = new SourceLocation(tempFile, new Uri(tempFile), 99, 1, SourceOriginKind.Xaml);
            Assert.That(_reader.ReadSnippet(outOfRange), Is.Null);
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    [Test]
    public void SourceSnippetReader_ReadsSharedWriteFileAndInvalidatesCacheOnChange()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"odt-snippet-{Guid.NewGuid():N}.axaml");
        try
        {
            File.WriteAllText(tempFile, "<Border\n  Width=\"100\" />\n");
            var reader = new SourceSnippetReader();
            var location = new SourceLocation(tempFile, new Uri(tempFile), 1, 1, SourceOriginKind.Xaml);

            using (var writer = new FileStream(tempFile, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete))
            {
                var snippet1 = reader.ReadSnippet(location);
                Assert.That(snippet1, Is.Not.Null);
                Assert.That(snippet1?.TargetStartTagText, Does.Contain("Width=\"100\""));

                var updated = Encoding.UTF8.GetBytes("<Border\n  Width=\"240\" Height=\"60\" />\n");
                writer.SetLength(0);
                writer.Write(updated);
                writer.Flush();
                File.SetLastWriteTimeUtc(tempFile, DateTime.UtcNow.AddSeconds(5));
            }

            var snippet2 = reader.ReadSnippet(location);
            Assert.That(snippet2, Is.Not.Null);
            Assert.That(snippet2?.TargetStartTagText, Does.Contain("Width=\"240\""));
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }
}
