using Avalonia;
using Avalonia.Threading;
using OpenDevTools.Avalonia.Internals;
using OpenDevTools.Avalonia.Services;

namespace OpenDevTools.Avalonia.Tests;

internal static class AvaloniaTestFixture
{
    private static readonly object Sync = new();
    private static bool _isInitialized;

    public static void RunOnUIThread(Action action)
    {
        EnsureInitialized();

        if (Dispatcher.UIThread.CheckAccess())
        {
            action();
            return;
        }

        Dispatcher.UIThread.Invoke(action);
    }

    public static void RunWithSession(Action<DevToolsSession> action, DevToolsOptions? options = null)
    {
        RunOnUIThread(() =>
        {
            var app = Application.Current;
            Assert.That(app, Is.Not.Null);
            if (app is null)
            {
                return;
            }

            var originalClock = AvaloniaInternals.GetGlobalClock();
            try
            {
                using var session = new DevToolsSession(app, options ?? new DevToolsOptions { PersistSettings = false });
                action(session);
            }
            finally
            {
                if (originalClock is not null)
                {
                    AvaloniaInternals.SetGlobalClock(originalClock);
                }
            }
        });
    }

    private static void EnsureInitialized()
    {
        lock (Sync)
        {
            if (_isInitialized)
            {
                return;
            }

            if (Application.Current is null)
            {
                AvaloniaHeadlessTestApp.BuildAvaloniaApp().SetupWithoutStarting();
            }

            _isInitialized = true;
        }
    }
}
