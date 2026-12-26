using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenDevTools.Avalonia.Common;
using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Services;
using OpenDevTools.Avalonia.Services.AiExport;
using OpenDevTools.Avalonia.Services.Events;
using OpenDevTools.Avalonia.Views;

namespace OpenDevTools.Avalonia.Tests.Services.AiExport;

[TestFixture]
public class DiagnosticFileExporterTests
{
    private const string FakeSecret = "sk-proj-1234567890abcdefghijklmnop";

    [Test]
    public void AiExportOptions_DefaultsToPointerFirstWithoutSourceContext()
    {
        var options = new AiExportOptions();
        Assert.That(options.IncludeSourceContext, Is.False);
    }

    [Test]
    public void EventsJsonlAndTsv_IncludeHopsSanitizeTabsAndRedactSecrets()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var app = Application.Current;
            Assert.That(app, Is.Not.Null);
            if (app is null)
            {
                return;
            }

            using var session = new DevToolsSession(app, new DevToolsOptions { PersistSettings = false });
            var button = new Button { Name = "Submit" };
            var now = DateTimeOffset.UtcNow;
            var entry = new RecordedEventEntry(
                sequenceId: 42,
                startTimestamp: now,
                endTimestamp: now,
                startStopwatchTicks: 100,
                endStopwatchTicks: 250,
                routedEvent: Button.ClickEvent,
                category: EventCategory.Control,
                source: TrackedElementRef.GetOrCreate(button),
                handledBy: TrackedElementRef.GetOrCreate(button),
                finalRoute: RoutingStrategies.Bubble,
                observedRoutes: RoutingStrategies.Tunnel | RoutingStrategies.Bubble,
                isHandled: true,
                payload: new EventPayloadSnapshot($"line1\tline2\n{FakeSecret}", null, null),
                hops: [new EventRouteHop(TrackedElementRef.GetOrCreate(button), RoutingStrategies.Bubble, 150, false, true, true)]);

            using var jsonBuffer = new MemoryStream();
            DiagnosticFileExporter.WriteEventsJsonl(
                jsonBuffer,
                [entry],
                session.SourceLocator,
                new SensitiveDataRedactor(AiRedactionMode.Secrets));
            var jsonLines = Encoding.UTF8.GetString(jsonBuffer.ToArray()).Split('\n', StringSplitOptions.RemoveEmptyEntries);

            using var tsvWriter = new StringWriter();
            DiagnosticFileExporter.WriteEventsTsv(
                tsvWriter,
                [entry],
                session.SourceLocator,
                new SensitiveDataRedactor(AiRedactionMode.Secrets));
            var tsvLines = tsvWriter.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);

            using var doc = JsonDocument.Parse(jsonLines[0]);
            var root = doc.RootElement;

            using (Assert.EnterMultipleScope())
            {
                Assert.That(jsonLines, Has.Length.EqualTo(1));
                Assert.That(root.GetProperty("seq").GetInt64(), Is.EqualTo(42));
                Assert.That(root.GetProperty("event").GetString(), Is.EqualTo("Button.Click"));
                Assert.That(root.GetProperty("hops").GetArrayLength(), Is.EqualTo(1));
                Assert.That(root.GetProperty("payload").GetString(), Does.Not.Contain(FakeSecret));

                Assert.That(tsvLines, Has.Length.EqualTo(2));
                Assert.That(tsvLines[0], Does.StartWith("seq\tts\toffset_ms\t"));
                Assert.That(tsvLines[1], Does.Not.Contain(FakeSecret));
                Assert.That(tsvLines[1].Split('\t'), Has.Length.EqualTo(12));
            }
        });
    }

    [Test]
    public void ConsoleJsonlAndTsv_RedactPropertiesAndExceptions()
    {
        var ex = new InvalidOperationException($"Bad key {FakeSecret}");
        var records = new[]
        {
            new DevToolsLogRecord
            {
                SequenceId = 7,
                Timestamp = DateTimeOffset.UtcNow,
                Level = DevToolsLogLevel.Error,
                Source = "App",
                Category = "Net",
                Message = $"Request\tfailed\nwith {FakeSecret}",
                Properties = [new KeyValuePair<string, object?>("apiKey", "my-secret-token-value")],
                Exception = ex,
            },
        };

        using var jsonBuffer = new MemoryStream();
        DiagnosticFileExporter.WriteConsoleJsonl(jsonBuffer, records, new SensitiveDataRedactor(AiRedactionMode.Secrets));
        var jsonText = Encoding.UTF8.GetString(jsonBuffer.ToArray()).TrimEnd('\n');

        using var tsvWriter = new StringWriter();
        DiagnosticFileExporter.WriteConsoleTsv(tsvWriter, records, new SensitiveDataRedactor(AiRedactionMode.Secrets));
        var tsvLines = tsvWriter.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);

        using var doc = JsonDocument.Parse(jsonText);
        var root = doc.RootElement;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(root.GetProperty("seq").GetInt64(), Is.EqualTo(7));
            Assert.That(root.GetProperty("message").GetString(), Does.Not.Contain(FakeSecret));
            Assert.That(root.GetProperty("properties").GetProperty("apiKey").GetString(), Does.Not.Contain("my-secret-token-value"));
            Assert.That(root.GetProperty("exception").GetProperty("message").GetString(), Does.Not.Contain(FakeSecret));

            Assert.That(tsvLines, Has.Length.EqualTo(2));
            Assert.That(tsvLines[1], Does.Not.Contain(FakeSecret));
            Assert.That(tsvLines[1].Split('\t'), Has.Length.EqualTo(8));
        }
    }

    [Test]
    public void ExportTempFiles_AndCopyFileExportPathAsync_WriteReadableFilesAndUpdateFeedback()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var app = Application.Current;
            Assert.That(app, Is.Not.Null);
            if (app is null)
            {
                return;
            }

            string? eventsPath = null;
            string? consolePath = null;
            try
            {
                using var session = new DevToolsSession(app, new DevToolsOptions { PersistSettings = false });
                var logRecord = new DevToolsLogRecord
                {
                    SequenceId = 1,
                    Timestamp = DateTimeOffset.UtcNow,
                    Level = DevToolsLogLevel.Warning,
                    Source = "App",
                    Message = "hello",
                };
                var consoleResult = DiagnosticFileExporter.ExportConsoleToTempFileAsync(
                    [logRecord],
                    new SensitiveDataRedactor(AiRedactionMode.Secrets),
                    DiagnosticExportFormat.Jsonl,
                    prefix: "console_test").GetAwaiter().GetResult();
                consolePath = consoleResult.FilePath;

                var eventsResult = DiagnosticFileExporter.ExportEventsToTempFileAsync(
                    [],
                    session.SourceLocator,
                    new SensitiveDataRedactor(AiRedactionMode.Secrets),
                    DiagnosticExportFormat.Tsv,
                    prefix: "events_test").GetAwaiter().GetResult();
                eventsPath = eventsResult.FilePath;

                string? copied = null;
                using var feedback = new CopyFeedbackState("Export", defaultIconKind: DevIconKind.Download);
                var defaultIcon = feedback.IconKind;
                var nullOk = feedback.CopyFileExportPathAsync((IClipboard?)null, consoleResult, "test").GetAwaiter().GetResult();
                var ok = feedback.CopyFileExportPathAsync(
                    text =>
                    {
                        copied = text;
                        return Task.CompletedTask;
                    },
                    consoleResult,
                    "test").GetAwaiter().GetResult();

                using (Assert.EnterMultipleScope())
                {
                    Assert.That(File.Exists(consolePath), Is.True);
                    Assert.That(File.Exists(eventsPath), Is.True);
                    Assert.That(defaultIcon, Is.EqualTo(DevIconKind.Download));
                    Assert.That(nullOk, Is.False);
                    Assert.That(ok, Is.True);
                    Assert.That(copied, Is.EqualTo(consolePath));
                    Assert.That(feedback.IsCopied, Is.True);
                    Assert.That(feedback.Label, Is.EqualTo("Path copied"));
                    Assert.That(feedback.FeedbackToolTip, Is.InstanceOf<DevToolTipContent>());
                }
            }
            finally
            {
                if (eventsPath is not null && File.Exists(eventsPath))
                {
                    File.Delete(eventsPath);
                }

                if (consolePath is not null && File.Exists(consolePath))
                {
                    File.Delete(consolePath);
                }
            }
        });
    }

    [Test]
    public void DevToolsWindow_RemovesDuplicateTopbarButton_AndRendersJoinedChevron()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var app = Application.Current;
            Assert.That(app, Is.Not.Null);
            if (app is null)
            {
                return;
            }

            using var session = new DevToolsSession(app, new DevToolsOptions { PersistSettings = false });
            var window = new DevToolsWindow(session) { Width = 1100, Height = 680 };
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                var splitButtons = window.GetVisualDescendants().OfType<AiCopySplitButton>().ToList();
                var visibleElementsSplit = splitButtons.FirstOrDefault(static b => b.IsEffectivelyVisible);
                Assert.That(visibleElementsSplit, Is.Not.Null);

                var primary = visibleElementsSplit?.GetVisualDescendants().OfType<Button>().FirstOrDefault(static b => b.Name == "PART_PrimaryButton");
                var dropdown = visibleElementsSplit?.GetVisualDescendants().OfType<Button>().FirstOrDefault(static b => b.Name == "PART_DropdownButton");
                var chevron = dropdown?.GetVisualDescendants().OfType<DevIcon>().FirstOrDefault(static i => i.Name == "PART_ChevronIcon");

                using (Assert.EnterMultipleScope())
                {
                    Assert.That(splitButtons.Count(static b => b.IsEffectivelyVisible), Is.EqualTo(1));
                    Assert.That(primary, Is.Not.Null);
                    Assert.That(dropdown, Is.Not.Null);
                    Assert.That(chevron, Is.Not.Null);
                    Assert.That(primary?.Bounds.Width ?? 0, Is.GreaterThan(0));
                    Assert.That(dropdown?.Bounds.Width ?? 0, Is.GreaterThanOrEqualTo(18));
                    Assert.That(chevron?.Bounds.Width ?? 0, Is.GreaterThan(0));
                    Assert.That(chevron?.Bounds.Height ?? 0, Is.GreaterThan(0));
                }
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void ExportTempFiles_ConcurrentCallsWithinSameSecond_ProduceDistinctPathsWithoutCollision()
    {
        var paths = new List<string>();
        try
        {
            var tasks = Enumerable.Range(0, 6)
                .Select(i => DiagnosticFileExporter.ExportConsoleToTempFileAsync(
                    [
                        new DevToolsLogRecord
                        {
                            SequenceId = i + 1,
                            Timestamp = DateTimeOffset.UtcNow,
                            Level = DevToolsLogLevel.Information,
                            Source = "App",
                            Message = $"entry-{i}",
                        },
                    ],
                    new SensitiveDataRedactor(AiRedactionMode.Secrets),
                    DiagnosticExportFormat.Jsonl,
                    prefix: "concurrent_console"))
                .ToArray();

            var results = Task.WhenAll(tasks).GetAwaiter().GetResult();
            foreach (var result in results)
            {
                paths.Add(result.FilePath);
            }

            using (Assert.EnterMultipleScope())
            {
                Assert.That(paths.Distinct(StringComparer.OrdinalIgnoreCase).Count(), Is.EqualTo(6));
                Assert.That(paths.All(File.Exists), Is.True);
            }
        }
        finally
        {
            foreach (var path in paths)
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
        }
    }

    [Test]
    public void ResolvePickerTopLevel_PrefersExplicitOwnerTopLevel()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var owner = new Window();
            try
            {
                var resolved = DiagnosticFileExporter.ResolvePickerTopLevel(owner);
                Assert.That(resolved, Is.SameAs(owner));
            }
            finally
            {
                owner.Close();
            }
        });
    }
}
