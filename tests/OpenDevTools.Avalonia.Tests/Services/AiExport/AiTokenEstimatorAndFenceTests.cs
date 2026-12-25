using OpenDevTools.Avalonia.Services.AiExport;

namespace OpenDevTools.Avalonia.Tests.Services.AiExport;

[TestFixture]
public class AiTokenEstimatorAndFenceTests
{
    [Test]
    public void EstimateTokens_AccountsForAsciiCodeAndCjkScripts()
    {
        Assert.Multiple(() =>
        {
            Assert.That(AiTokenEstimator.EstimateTokens(null), Is.EqualTo(0));
            Assert.That(AiTokenEstimator.EstimateTokens(string.Empty), Is.EqualTo(0));
            Assert.That(AiTokenEstimator.EstimateTokens("abcd"), Is.EqualTo(1));

            var asciiTokens = AiTokenEstimator.EstimateTokens("hello world test");
            var cjkTokens = AiTokenEstimator.EstimateTokens("中文界面调试导出文本信息");
            var codeTokens = AiTokenEstimator.EstimateTokens("<Border Background=\"{DynamicResource X}\"/>");

            Assert.That(cjkTokens, Is.GreaterThan(asciiTokens * 0.5));
            Assert.That(codeTokens, Is.GreaterThan(AiTokenEstimator.EstimateTokens(new string('a', "<Border Background=\"{DynamicResource X}\"/>".Length))));
        });
    }

    [Test]
    public void InlineCode_EscapesBackticksAndNewlines()
    {
        Assert.Multiple(() =>
        {
            Assert.That(MarkdownFence.InlineCode(null), Is.EqualTo("``"));
            Assert.That(MarkdownFence.InlineCode("plain"), Is.EqualTo("`plain`"));
            Assert.That(MarkdownFence.InlineCode("a`b"), Is.EqualTo("``a`b``"));
            Assert.That(MarkdownFence.InlineCode("`edge`"), Is.EqualTo("`` `edge` ``"));
            Assert.That(MarkdownFence.InlineCode("line1\r\nline2"), Is.EqualTo("`line1 ↵ line2`"));
        });
    }

    [Test]
    public void CodeBlock_ExpandsFenceBeyondEmbeddedBackticks()
    {
        var snippet = "```xml\n<TextBlock/>\n```";
        var block = MarkdownFence.CodeBlock(snippet, "markdown");

        Assert.Multiple(() =>
        {
            Assert.That(block, Does.StartWith("````markdown\n"));
            Assert.That(block, Does.EndWith("\n````"));
            Assert.That(block, Does.Contain(snippet));
        });
    }

    [Test]
    public void TruncateHelpers_RespectLimitKeepSurrogatesAndEmitMarker()
    {
        var text = "Prefix-" + string.Concat(Enumerable.Repeat("😀", 40)) + "-Suffix";
        var headTrimmed = MarkdownFence.TruncateWithMarker(text, 40);
        var middleTrimmed = MarkdownFence.TruncateMiddleWithMarker(text, 48);

        Assert.Multiple(() =>
        {
            Assert.That(headTrimmed.Length, Is.LessThanOrEqualTo(40));
            Assert.That(headTrimmed, Does.Contain("chars)"));
            Assert.That(middleTrimmed.Length, Is.LessThanOrEqualTo(48));
            Assert.That(middleTrimmed, Does.StartWith("Prefix-"));
            Assert.That(middleTrimmed, Does.EndWith("-Suffix"));
            Assert.That(middleTrimmed, Does.Contain("chars)"));
            Assert.That(HasBrokenSurrogate(headTrimmed), Is.False);
            Assert.That(HasBrokenSurrogate(middleTrimmed), Is.False);
        });
    }

    private static bool HasBrokenSurrogate(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsHighSurrogate(text[i]))
            {
                if (i + 1 >= text.Length || !char.IsLowSurrogate(text[i + 1]))
                {
                    return true;
                }

                i++;
            }
            else if (char.IsLowSurrogate(text[i]))
            {
                return true;
            }
        }

        return false;
    }
}
