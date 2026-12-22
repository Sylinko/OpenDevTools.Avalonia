using OpenDevTools.Avalonia.Common;

namespace OpenDevTools.Avalonia.Tests.Common;

[TestFixture]
public class CaptureFilterTests
{
    [Test]
    public void MatchesGlob_SupportsWildcardsCaseInsensitively_AndHandlesPathologicalPattern()
    {
        Assert.Multiple(() =>
        {
            Assert.That(CaptureFilter.MatchesGlob("PointerMoved", "pointer*"), Is.True);
            Assert.That(CaptureFilter.MatchesGlob("PointerMoved", "*MOVED"), Is.True);
            Assert.That(CaptureFilter.MatchesGlob("KeyUp", "Key??"), Is.True);
            Assert.That(CaptureFilter.MatchesGlob("KeyUp", "Key?"), Is.False);
            Assert.That(CaptureFilter.MatchesGlob("Avalonia/Visual", "avalonia/*"), Is.True);
            Assert.That(CaptureFilter.MatchesGlob("a", "***"), Is.True);
            Assert.That(CaptureFilter.MatchesGlob(string.Empty, "***"), Is.True);
            Assert.That(CaptureFilter.MatchesGlob(string.Empty, "?"), Is.False);
            Assert.That(CaptureFilter.MatchesGlob(new string('a', 40) + "b", "*a*a*a*a*a*a*a*a*a*a*c"), Is.False);
        });
    }

    [Test]
    public void ParseAndIsAllowedPair_SupportsIncludeExcludeAndExcludeWins()
    {
        Assert.That(CaptureFilter.Parse("  , ; ").IsEmpty, Is.True);
        Assert.That(CaptureFilter.Empty.IsAllowedPair("InputElement", '.', "PointerMoved"), Is.True);

        var excludeOnly = CaptureFilter.Parse("-PointerMoved; !Avalonia/Visual");
        Assert.Multiple(() =>
        {
            Assert.That(excludeOnly.IsAllowedPair("InputElement", '.', "PointerMoved"), Is.False);
            Assert.That(excludeOnly.IsAllowedPair("InputElement", '.', "PointerPressed"), Is.True);
            Assert.That(excludeOnly.IsAllowedPair("Avalonia", '/', "Visual"), Is.False);
            Assert.That(excludeOnly.IsAllowedPair("Avalonia", '/', "Binding"), Is.True);
        });

        var includeAndExclude = CaptureFilter.Parse("InputElement.*, -*Moved");
        Assert.Multiple(() =>
        {
            Assert.That(includeAndExclude.IsAllowedPair("InputElement", '.', "PointerPressed"), Is.True);
            Assert.That(includeAndExclude.IsAllowedPair("InputElement", '.', "PointerMoved"), Is.False);
            Assert.That(includeAndExclude.IsAllowedPair("Button", '.', "Click"), Is.False);
        });

        var prefixOnly = CaptureFilter.Parse("-Avalonia");
        Assert.Multiple(() =>
        {
            Assert.That(prefixOnly.IsAllowedPair("Avalonia", '/', "Visual"), Is.False);
            Assert.That(prefixOnly.IsAllowedPair("Avalonia", '/', null), Is.False);
            Assert.That(prefixOnly.IsAllowedPair("Trace", '/', "App"), Is.True);
        });
    }

    [Test]
    public void Parse_SupportsMultilineCommentLines_AndMixedInlineSeparators()
    {
        var filter = CaptureFilter.Parse(
            """
            # Global comment
              # Indented comment
            InputElement.*, -*Hover
            !InputElement.PointerMoved; -KeyUp
            """);

        Assert.Multiple(() =>
        {
            Assert.That(filter.IsAllowedPair("InputElement", '.', "PointerPressed"), Is.True);
            Assert.That(filter.IsAllowedPair("InputElement", '.', "PointerMoved"), Is.False);
            Assert.That(filter.IsAllowedPair("InputElement", '.', "PointerHover"), Is.False);
            Assert.That(filter.IsAllowedPair("InputElement", '.', "KeyUp"), Is.False);
            Assert.That(filter.IsAllowedPair("Button", '.', "Click"), Is.False);
        });

        Assert.That(CaptureFilter.Parse("# only comments\r\n   # another\n").IsEmpty, Is.True);
    }

    [Test]
    public void AppendExclude_AppendsOnNewLine_PreservesComments_AndDeduplicatesCaseInsensitively()
    {
        Assert.Multiple(() =>
        {
            Assert.That(CaptureFilter.AppendExclude(string.Empty, "InputElement.PointerMoved"), Is.EqualTo("-InputElement.PointerMoved"));
            Assert.That(
                CaptureFilter.AppendExclude("-InputElement.PointerMoved", "Avalonia/Visual"),
                Is.EqualTo("-InputElement.PointerMoved\n-Avalonia/Visual"));
            Assert.That(
                CaptureFilter.AppendExclude("# keep this comment\r\n-InputElement.PointerMoved", "Avalonia/Visual"),
                Is.EqualTo("# keep this comment\n-InputElement.PointerMoved\n-Avalonia/Visual"));
            Assert.That(
                CaptureFilter.AppendExclude("# keep\n!inputelement.pointermoved", "InputElement.PointerMoved"),
                Is.EqualTo("# keep\n!inputelement.pointermoved"));
            Assert.That(
                CaptureFilter.AppendExclude("Button.*, -KeyDown", "button.click"),
                Is.EqualTo("Button.*, -KeyDown\n-button.click"));
        });
    }

    [Test]
    public void ParseAndAppendExclude_HandleInlineComments_SpecialChars_SpacedPrefixDedup_AndRulesEqual()
    {
        var filterWithInlineComment = CaptureFilter.Parse("-PointerMoved, # ignore pointer move\n-Avalonia/Visual");
        Assert.Multiple(() =>
        {
            Assert.That(filterWithInlineComment.IsAllowedPair("InputElement", '.', "PointerMoved"), Is.False);
            Assert.That(filterWithInlineComment.IsAllowedPair("InputElement", '.', "PointerPressed"), Is.True);
            Assert.That(filterWithInlineComment.IsAllowedPair("Avalonia", '/', "Visual"), Is.False);
            Assert.That(filterWithInlineComment.IsAllowedPair("Avalonia", '/', "Binding"), Is.True);
        });

        Assert.Multiple(() =>
        {
            Assert.That(
                CaptureFilter.AppendExclude("- InputElement.PointerMoved", "InputElement.PointerMoved"),
                Is.EqualTo("- InputElement.PointerMoved"));
            Assert.That(
                CaptureFilter.AppendExclude(string.Empty, "-MyService<int, string>"),
                Is.EqualTo("-MyService<int? string>"));
            Assert.That(
                CaptureFilter.AppendExclude("# comment\r\n-PointerMoved", "   "),
                Is.EqualTo("# comment\n-PointerMoved"));
        });

        var sanitizedFilter = CaptureFilter.Parse(CaptureFilter.AppendExclude(string.Empty, "MyService<int, string>"));
        Assert.Multiple(() =>
        {
            Assert.That(sanitizedFilter.IsAllowedPair("App", '/', "MyService<int, string>"), Is.False);
            Assert.That(sanitizedFilter.IsAllowedPair("App", '/', "OtherCategory"), Is.True);
        });

        var a = CaptureFilter.Parse(
            """
            # Header
            InputElement.*, -*Moved # inline comment
            -KeyUp
            """);
        var b = CaptureFilter.Parse("-keyup; inputelement.*; -*MOVED");
        var c = CaptureFilter.Parse("-KeyUp; InputElement.*");
        Assert.Multiple(() =>
        {
            Assert.That(a.RulesEqual(b), Is.True);
            Assert.That(a.RulesEqual(c), Is.False);
        });

        var longPrefix = new string('A', 200);
        var longSuffix = new string('B', 100);
        var longExclude = CaptureFilter.Parse($"-{longPrefix}/{longSuffix}");
        Assert.Multiple(() =>
        {
            Assert.That(longExclude.IsAllowedPair(longPrefix, '/', longSuffix), Is.False);
            Assert.That(longExclude.IsAllowedPair(longPrefix, '/', "Other"), Is.True);
        });
    }
}
