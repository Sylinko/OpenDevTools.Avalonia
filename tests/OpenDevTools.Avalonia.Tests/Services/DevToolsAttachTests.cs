using Avalonia;
using OpenDevTools.Avalonia.Internals;
using OpenDevTools.Avalonia.Services;

namespace OpenDevTools.Avalonia.Tests.Services;

[TestFixture]
public class DevToolsAttachTests
{
    [Test]
    public void AttachDevTools_ReplacesExistingSingletonAndSupportsOpenDevTools()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var app = Application.Current;
            Assert.That(app, Is.Not.Null);
            if (app is null)
            {
                return;
            }

            var originalClock = AvaloniaInternals.GetGlobalClock();
            Assert.That(app.OpenDevTools(), Is.False);

            var handle1 = app.AttachDevTools(new DevToolsOptions { PersistSettings = false });
            try
            {
                var clock1 = AvaloniaInternals.GetGlobalClock();
                Assert.That(clock1, Is.Not.SameAs(originalClock));

                var handle2 = app.AttachDevTools(new DevToolsOptions { PersistSettings = false });
                try
                {
                    var clock2 = AvaloniaInternals.GetGlobalClock();
                    Assert.That(clock2, Is.InstanceOf<ControllableClockService>());
                    if (clock2 is ControllableClockService controllable2)
                    {
                        Assert.That(controllable2.RealClock, Is.SameAs(originalClock));
                    }

                    // Disposing the replaced handle must not restore or disturb the newer session.
                    handle1.Dispose();
                    Assert.That(AvaloniaInternals.GetGlobalClock(), Is.SameAs(clock2));
                    Assert.That(app.OpenDevTools(DevToolsViewKind.Events), Is.True);
                }
                finally
                {
                    handle2.Dispose();
                }

                Assert.That(app.OpenDevTools(), Is.False);
                Assert.That(AvaloniaInternals.GetGlobalClock(), Is.SameAs(originalClock));
            }
            finally
            {
                handle1.Dispose();
                if (originalClock is not null)
                {
                    AvaloniaInternals.SetGlobalClock(originalClock);
                }
            }
        });
    }

    [Test]
    public void SessionHandle_OffUiThreadDispose_DoesNotConsumeHandle()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var app = Application.Current;
            Assert.That(app, Is.Not.Null);
            if (app is null)
            {
                return;
            }

            var originalClock = AvaloniaInternals.GetGlobalClock();
            var handle = app.AttachDevTools(new DevToolsOptions { PersistSettings = false });
            try
            {
                Task.Run(() => Assert.Throws<InvalidOperationException>(() => handle.Dispose())).GetAwaiter().GetResult();
                Assert.That(app.OpenDevTools(), Is.True);

                handle.Dispose();
                Assert.That(app.OpenDevTools(), Is.False);
            }
            finally
            {
                handle.Dispose();
                if (originalClock is not null)
                {
                    AvaloniaInternals.SetGlobalClock(originalClock);
                }
            }
        });
    }
}
