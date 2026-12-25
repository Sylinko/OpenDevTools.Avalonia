using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using OpenDevTools.Avalonia.Common;
using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Inspection.Properties;
using OpenDevTools.Avalonia.Services;
using OpenDevTools.Avalonia.Services.AiExport;
using OpenDevTools.Avalonia.Services.Events;

namespace OpenDevTools.Avalonia.Tests.Services.AiExport;

[TestFixture]
public class AiExportServiceTests
{
    [Test]
    public void ElementSnapshot_CollapsesWrappersFoldsRepeatersAndFlagsAnomalies()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var app = Application.Current;
            Assert.That(app, Is.Not.Null);
            if (app is null)
            {
                return;
            }

            var repeatedPanel = new StackPanel { Name = "Repeater" };
            for (var i = 0; i < 8; i++)
            {
                repeatedPanel.Children.Add(new Border { Width = 20, Height = 10 });
            }

            var hiddenChild = new TextBlock { Name = "HiddenLabel", Text = "Invisible", IsVisible = false };
            var wrapper = new Border
            {
                Child = new Border
                {
                    Child = new TextBlock { Name = "InnerLabel", Text = "Visible" },
                },
            };

            var root = new StackPanel
            {
                Name = "RootPanel",
                Children = { wrapper, hiddenChild, repeatedPanel },
            };

            var window = new Window { Width = 400, Height = 300, Content = root };
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                using var session = new DevToolsSession(app, new DevToolsOptions { PersistSettings = false });
                var snapshot = session.AiExportService.ExportElementSnapshot(root, includeLayoutAndStyles: false, includeSubtree: true);
                var layout = session.AiExportService.ExportLayout(hiddenChild);

                using (Assert.EnterMultipleScope())
                {
                    Assert.That(snapshot.Markdown, Does.Contain("[HIDDEN]"));
                    Assert.That(snapshot.Markdown, Does.Contain("InnerLabel"));
                    Assert.That(snapshot.Markdown, Does.Contain("similar"));
                    Assert.That(layout.Markdown, Does.Contain("Hidden"));
                }
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void IssueBundle_AndStylesReport_IncludePrioritizedLogsChangesAndOverriddenStyles()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var app = Application.Current;
            Assert.That(app, Is.Not.Null);
            if (app is null)
            {
                return;
            }

            var button = new Button { Name = "SaveBtn", Content = "Save", Background = Brushes.CornflowerBlue };
            var style = new Style(x => x.OfType<Button>());
            style.Setters.Add(new Setter(TemplatedControl.BackgroundProperty, Brushes.Gray));
            var window = new Window { Width = 300, Height = 200, Content = button };
            window.Styles.Add(style);
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                using var session = new DevToolsSession(app, new DevToolsOptions { PersistSettings = false });

                session.ChangeLedger.RecordMutation(new PropertyMutationRecord(
                    button,
                    "Button#SaveBtn.Content",
                    nameof(Button.Content),
                    ContentControl.ContentProperty,
                    "Old",
                    "Save",
                    DateTimeOffset.Now,
                    RootTarget: button));

                session.LogCollector.Log(
                    DevToolsLogLevel.Error,
                    "Request failed with token sk-proj-1234567890abcdefghijklmnop",
                    source: "App",
                    category: "Auth",
                    exception: new InvalidOperationException("Boom"));

                var bundle = session.AiExportService.ExportIssueBundle(button);
                var stylesReport = session.AiExportService.ExportStyles(button);

                Assert.Multiple(() =>
                {
                    Assert.That(bundle.Markdown, Does.StartWith("# OpenDevTools Issue Bundle"));
                    Assert.That(bundle.Markdown, Does.Contain("Recent Console Warnings & Errors"));
                    Assert.That(bundle.Markdown, Does.Contain("Pending Runtime Changes"));
                    Assert.That(bundle.Markdown, Does.Not.Contain("sk-proj-1234567890abcdefghijklmnop"));
                    Assert.That(bundle.RedactedCount, Is.GreaterThanOrEqualTo(1));
                    Assert.That(stylesReport.Markdown, Does.Contain("overridden by LocalValue"));
                });
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void ConsoleAndEventExports_FilterWarningsFoldPassThroughHopsAndPreserveScope()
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
            var logs = new[]
            {
                new DevToolsLogRecord { SequenceId = 1, Timestamp = DateTimeOffset.Now, Level = DevToolsLogLevel.Information, Source = "App", Category = "Info", Message = "Routine message" },
                new DevToolsLogRecord { SequenceId = 2, Timestamp = DateTimeOffset.Now, Level = DevToolsLogLevel.Warning, Source = "App", Category = "Warn", Message = "Slow query" },
                new DevToolsLogRecord { SequenceId = 3, Timestamp = DateTimeOffset.Now, Level = DevToolsLogLevel.Error, Source = "App", Category = "Err", Message = "Failed", Exception = new InvalidOperationException("Bad state") },
            };

            var warnResult = session.AiExportService.ExportConsoleLogs(logs, "Hidden sources: Avalonia", errorsAndWarningsOnly: true);

            var root = new Border { Name = "Host" };
            var child1 = new Border { Name = "Pass1" };
            var child2 = new Border { Name = "Pass2" };
            var child3 = new Border { Name = "Pass3" };
            var child4 = new Border { Name = "Pass4" };
            var leaf = new Button { Name = "Leaf" };

            var hops = new[]
            {
                new EventRouteHop(TrackedElementRef.GetOrCreate(root), RoutingStrategies.Tunnel, durationTicks: 10, handledBefore: false, handledAfter: false, didHandle: false),
                new EventRouteHop(TrackedElementRef.GetOrCreate(child1), RoutingStrategies.Tunnel, durationTicks: 10, handledBefore: false, handledAfter: false, didHandle: false),
                new EventRouteHop(TrackedElementRef.GetOrCreate(child2), RoutingStrategies.Tunnel, durationTicks: 10, handledBefore: false, handledAfter: false, didHandle: false),
                new EventRouteHop(TrackedElementRef.GetOrCreate(child3), RoutingStrategies.Tunnel, durationTicks: 10, handledBefore: false, handledAfter: false, didHandle: false),
                new EventRouteHop(TrackedElementRef.GetOrCreate(child4), RoutingStrategies.Tunnel, durationTicks: 10, handledBefore: false, handledAfter: false, didHandle: false),
                new EventRouteHop(TrackedElementRef.GetOrCreate(leaf), RoutingStrategies.Bubble, durationTicks: 20, handledBefore: false, handledAfter: true, didHandle: true),
            };
            var now = DateTimeOffset.Now;
            var recorded = new RecordedEventEntry(
                sequenceId: 1,
                startTimestamp: now,
                endTimestamp: now,
                startStopwatchTicks: 0,
                endStopwatchTicks: 70,
                routedEvent: Button.ClickEvent,
                category: EventCategory.Control,
                source: TrackedElementRef.GetOrCreate(leaf),
                handledBy: TrackedElementRef.GetOrCreate(leaf),
                finalRoute: RoutingStrategies.Bubble,
                observedRoutes: RoutingStrategies.Tunnel | RoutingStrategies.Bubble,
                isHandled: true,
                payload: new EventPayloadSnapshot("token=sk-proj-1234567890abcdefghijklmnop", null, null),
                hops: hops);

            var singleEvent = session.AiExportService.ExportSingleEvent(recorded);
            var trace = session.AiExportService.ExportEventTrace([recorded], "Target: Button#Leaf; Handled only");

            Assert.Multiple(() =>
            {
                Assert.That(warnResult.Markdown, Does.Contain("Hidden sources: Avalonia"));
                Assert.That(warnResult.Markdown, Does.Contain("Warning/Error/Fatal only"));
                Assert.That(warnResult.Markdown, Does.Not.Contain("Routine message"));
                Assert.That(warnResult.Markdown, Does.Contain("Slow query"));
                Assert.That(warnResult.Markdown, Does.Contain("Bad state"));

                Assert.That(singleEvent.Markdown, Does.Contain("pass-through hops collapsed"));
                Assert.That(singleEvent.Markdown, Does.Not.Contain("sk-proj-1234567890abcdefghijklmnop"));
                Assert.That(trace.Markdown, Does.Contain("Target: Button#Leaf; Handled only"));
            });
        });
    }

    [Test]
    public void CopyFeedbackState_CopyAiResultAsync_SetsTokenLabelAndWarningFlag()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            string? written = null;
            using var feedback = new CopyFeedbackState("Copy for AI");
            var result = new AiExportResult(
                Markdown: "# Sample\n> ok",
                Preset: AiExportPreset.Standard,
                RedactionMode: AiRedactionMode.Secrets,
                CharCount: 13,
                EstimatedTokens: 4,
                BudgetCharacters: 16_000,
                BudgetTokens: 4_000,
                WasTruncated: true,
                OmittedItemCount: 3,
                RedactedCount: 1,
                Sections: [new AiExportSectionStat("Sample", 13, 4, 3)]);

            var nullOk = feedback.CopyAiResultAsync((IClipboard?)null, result, "test").GetAwaiter().GetResult();
            var ok = feedback.CopyAiResultAsync(
                text =>
                {
                    written = text;
                    return Task.CompletedTask;
                },
                result,
                "test").GetAwaiter().GetResult();

            using (Assert.EnterMultipleScope())
            {
                Assert.That(nullOk, Is.False);
                Assert.That(ok, Is.True);
                Assert.That(written, Is.EqualTo(result.Markdown));
                Assert.That(feedback.IsCopied, Is.True);
                Assert.That(feedback.IsWarning, Is.True);
                Assert.That(feedback.IconKind, Is.EqualTo(DevIconKind.AlertTriangle));
                Assert.That(feedback.Label, Does.Contain("tok"));
                Assert.That(feedback.FeedbackToolTip, Is.InstanceOf<DevToolTipContent>());
            }
        });
    }
}
