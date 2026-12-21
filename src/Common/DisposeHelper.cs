namespace OpenDevTools.Avalonia.Common;

internal static class DisposeHelper
{
    public static void DisposeToDefault<T>(ref T? disposable) where T : IDisposable
    {
        if (disposable is null)
        {
            return;
        }

        var instance = disposable;
        disposable = default;
        instance.Dispose();
    }

    public static void CancelAndDisposeToDefault(ref CancellationTokenSource? cts)
    {
        if (cts is null)
        {
            return;
        }

        var instance = cts;
        cts = null;
        try
        {
            instance.Cancel();
        }
        finally
        {
            instance.Dispose();
        }
    }
}