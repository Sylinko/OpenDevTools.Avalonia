using Avalonia.Input.Platform;
using Avalonia.Threading;
using OpenDevTools.Avalonia.Common;
using OpenDevTools.Avalonia.Controls;

namespace OpenDevTools.Avalonia.Tests.Services;

[TestFixture]
public class CopyFeedbackAndDebounceTests
{
    [Test]
    public void CopyFeedbackState_CopyAsync_OnlyTriggersOnSuccess_AndDoesNotTriggerOnFailureOrNull()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            using var state = new CopyFeedbackState("Copy for AI");
            Assert.Multiple(() =>
            {
                Assert.That(state.IsCopied, Is.False);
                Assert.That(state.Label, Is.EqualTo("Copy for AI"));
                Assert.That(state.IconKind, Is.EqualTo(DevIconKind.Copy));
            });

            // Null clipboard and empty text return false without triggering feedback.
            Assert.That(state.CopyAsync((IClipboard?)null, "hello", "ctx").GetAwaiter().GetResult(), Is.False);
            Assert.That(state.IsCopied, Is.False);

            var calls = 0;
            string? lastText = null;

            Task OkWrite(string text)
            {
                calls++;
                lastText = text;
                return Task.CompletedTask;
            }

            Assert.That(state.CopyAsync(OkWrite, string.Empty, "ctx").GetAwaiter().GetResult(), Is.False);
            Assert.Multiple(() =>
            {
                Assert.That(calls, Is.EqualTo(0));
                Assert.That(state.IsCopied, Is.False);
            });

            // Failing write returns false and never shows fake success.
            var failCalls = 0;

            Task FailingWrite(string _)
            {
                failCalls++;
                return Task.FromException(new IOException("Clipboard busy"));
            }

            Assert.That(state.CopyAsync(FailingWrite, "payload", "ctx").GetAwaiter().GetResult(), Is.False);
            Assert.Multiple(() =>
            {
                Assert.That(failCalls, Is.EqualTo(1));
                Assert.That(state.IsCopied, Is.False);
                Assert.That(state.Label, Is.EqualTo("Copy for AI"));
                Assert.That(state.IconKind, Is.EqualTo(DevIconKind.Copy));
            });

            // Successful write triggers feedback.
            Assert.That(state.CopyAsync(OkWrite, "payload", "ctx").GetAwaiter().GetResult(), Is.True);
            Dispatcher.UIThread.RunJobs();
            Assert.Multiple(() =>
            {
                Assert.That(lastText, Is.EqualTo("payload"));
                Assert.That(state.IsCopied, Is.True);
                Assert.That(state.Label, Is.EqualTo("Copied"));
                Assert.That(state.IconKind, Is.EqualTo(DevIconKind.Check));
            });
        });
    }

    [Test]
    public void CopyFeedbackState_ResetAndDispose_ClearsStateCleanly()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var state = new CopyFeedbackState("Copy");
            state.Trigger();
            Assert.Multiple(() =>
            {
                Assert.That(state.IsCopied, Is.True);
                Assert.That(state.Label, Is.EqualTo("Copied"));
                Assert.That(state.IconKind, Is.EqualTo(DevIconKind.Check));
            });

            state.Reset();
            Assert.Multiple(() =>
            {
                Assert.That(state.IsCopied, Is.False);
                Assert.That(state.Label, Is.EqualTo("Copy"));
                Assert.That(state.IconKind, Is.EqualTo(DevIconKind.Copy));
            });

            state.Dispose();
            state.Trigger();
            Assert.That(state.IsCopied, Is.False);
        });
    }

    [Test]
    public void DebounceExecutor_ThreadPoolTimer_HonorsMaximumDelayUnderContinuousTriggers()
    {
        using var fired = new ManualResetEventSlim(false);
        var fireCount = 0;
        using var debouncer = new DebounceExecutor<ThreadPoolDebounceTimer>(
            () =>
            {
                Interlocked.Increment(ref fireCount);
                fired.Set();
            },
            delay: TimeSpan.FromMilliseconds(120),
            maximumDelay: TimeSpan.FromMilliseconds(180));

        // Keep re-triggering faster than Delay; MaximumDelay must still force execution.
        for (var i = 0; i < 6; i++)
        {
            debouncer.Trigger();
            Thread.Sleep(40);
            if (fired.IsSet)
            {
                break;
            }
        }

        Assert.That(fired.Wait(TimeSpan.FromSeconds(2)), Is.True);
        Assert.That(Volatile.Read(ref fireCount), Is.EqualTo(1));

        // Cancel must prevent any subsequent scheduled firing.
        fired.Reset();
        debouncer.Trigger();
        debouncer.Cancel();
        Assert.That(fired.Wait(TimeSpan.FromMilliseconds(250)), Is.False);
        Assert.That(Volatile.Read(ref fireCount), Is.EqualTo(1));
    }
}
