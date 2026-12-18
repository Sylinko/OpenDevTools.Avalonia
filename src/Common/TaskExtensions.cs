using System.Diagnostics;

namespace ClassicDiagnostics.Avalonia.Common;

internal static class TaskExtensions
{
    public static void Detach(this Task task, string? context = null)
    {
        if (task.IsCompletedSuccessfully)
        {
            return;
        }

        task.ContinueWith(
            static (completedTask, state) =>
            {
                if (completedTask.Exception is { } exception)
                {
                    var prefix = state as string ?? "Detached task failed";
                    Trace.WriteLine($"[ClassicDiagnostics] {prefix}: {exception.Flatten()}");
                }
            },
            context,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }
}