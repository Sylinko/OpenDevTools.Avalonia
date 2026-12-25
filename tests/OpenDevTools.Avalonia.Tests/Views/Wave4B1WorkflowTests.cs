using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Inspection.Properties;
using OpenDevTools.Avalonia.Inspection.Trees;
using OpenDevTools.Avalonia.Services;
using OpenDevTools.Avalonia.Services.SourceMapping;
using OpenDevTools.Avalonia.Views;
using OpenDevTools.Avalonia.Views.Changes;
using OpenDevTools.Avalonia.Views.Console;

namespace OpenDevTools.Avalonia.Tests.Views;

[TestFixture]
public class Wave4B1WorkflowTests
{
    private sealed class SyntheticStackException(string message, string stackTrace) : Exception(message)
    {
        public override string StackTrace => stackTrace;
    }

    [Test]
    public void ToastService_CapsAtThree_ExecutesAction_AndDismisses()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            using var service = new DevToolsToastService();
            var actionCalled = 0;

            var first = service.Show("First", DevToolsToastSeverity.Info, TimeSpan.Zero);
            service.Show("Second", DevToolsToastSeverity.Success, TimeSpan.Zero);
            var third = service.Show("Third", DevToolsToastSeverity.Warning, TimeSpan.Zero, "Undo", () => actionCalled++);
            service.Show("Fourth", DevToolsToastSeverity.Error, TimeSpan.Zero);

            Assert.Multiple(() =>
            {
                Assert.That(service.Toasts, Has.Count.EqualTo(3));
                Assert.That(service.Toasts, Does.Not.Contain(first));
                Assert.That(third?.HasAction, Is.True);
            });

            third?.ActionCommand?.Execute(null);
            Assert.Multiple(() =>
            {
                Assert.That(actionCalled, Is.EqualTo(1));
                Assert.That(service.Toasts, Has.Count.EqualTo(2));
            });

            service.Clear();
            Assert.That(service.Toasts, Is.Empty);
        });
    }

    [Test]
    public void SourceNavigationService_OnFailure_InvokesToastCallback()
    {
        AvaloniaTestFixture.RunWithSession(session =>
        {
            var nav = new SourceNavigationService(
                new DevToolsOptions(),
                session.Settings,
                processStarter: static _ => false,
                onOpenFailed: msg => session.ToastService.Show(msg, DevToolsToastSeverity.Warning, TimeSpan.Zero));

            var loc = new SourceLocation("E:\\NonExistent\\Sample.axaml", new Uri("file:///E:/NonExistent/Sample.axaml"), 12, 1, SourceOriginKind.Xaml);
            var result = nav.Open(loc);

            Assert.Multiple(() =>
            {
                Assert.That(result.Success, Is.False);
                Assert.That(session.ToastService.Toasts, Has.Count.EqualTo(1));
                Assert.That(session.ToastService.Toasts[0].Severity, Is.EqualTo(DevToolsToastSeverity.Warning));
            });
        });
    }

    [Test]
    public void ChangesViewModel_RowLocatePassesProperty_AndRevertAllShowsUndoToast()
    {
        AvaloniaTestFixture.RunWithSession(session =>
        {
            var target = new Border { Name = "Card", Background = Brushes.Gray };
            var hostWindow = new Window { Width = 300, Height = 200, Content = target };
            hostWindow.Show();
            try
            {
                target.Background = Brushes.Teal;
                session.ChangeLedger.RecordMutation(new PropertyMutationRecord(
                    target,
                    "Border#Card.Background",
                    nameof(Border.Background),
                    Border.BackgroundProperty,
                    Brushes.Gray,
                    Brushes.Teal,
                    DateTimeOffset.Now,
                    RootTarget: target,
                    OldPriority: BindingPriority.LocalValue,
                    HadLocalValue: true));

                object? locatedTarget = null;
                AvaloniaProperty? locatedProperty = null;
                using var vm = new ChangesViewModel(
                    session,
                    static () => null,
                    (t, p) =>
                    {
                        locatedTarget = t;
                        locatedProperty = p;
                    });
                Dispatcher.UIThread.RunJobs();

                var item = vm.Groups.SelectMany(g => g.Items).First();
                Assert.That(item.CanLocateElement, Is.True);
                item.LocateElementCommand.Execute(null);
                Assert.Multiple(() =>
                {
                    Assert.That(locatedTarget, Is.SameAs(target));
                    Assert.That(locatedProperty, Is.SameAs(Border.BackgroundProperty));
                });

                vm.RevertAllCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                Assert.Multiple(() =>
                {
                    Assert.That(target.Background, Is.SameAs(Brushes.Gray));
                    Assert.That(session.ChangeLedger.TotalCount, Is.Zero);
                    Assert.That(session.ToastService.Toasts, Has.Count.EqualTo(1));
                    Assert.That(session.ToastService.Toasts[0].ActionLabel, Is.EqualTo("Undo"));
                });

                // Executing Undo restores both live value and ledger entry.
                session.ToastService.Toasts[0].ActionCommand?.Execute(null);
                Dispatcher.UIThread.RunJobs();
                Assert.Multiple(() =>
                {
                    Assert.That(target.Background, Is.SameAs(Brushes.Teal));
                    Assert.That(session.ChangeLedger.TotalCount, Is.EqualTo(1));
                });
            }
            finally
            {
                hostWindow.Close();
            }
        });
    }

    [Test]
    public void ConsoleTab_UnreadErrorFatalBadge_IgnoresInfoWarnAndClearsOnSelect()
    {
        AvaloniaTestFixture.RunWithSession(session =>
        {
            var window = new DevToolsWindow(session) { Width = 960, Height = 600 };
            window.Show();
            try
            {
                window.ViewModel.SelectView(DevToolsViewKind.Elements);
                session.LogCollector.SetDevToolsWindowOpen(true);

                var consoleTab = window.ViewModel.Tabs.First(t => t.Kind == DevToolsViewKind.Console);
                Assert.That(consoleTab.IsDangerBadge, Is.True);
                Assert.That(consoleTab.BadgeCount, Is.Zero);

                session.LogCollector.Log(DevToolsLogLevel.Information, "info msg", source: "App");
                session.LogCollector.Log(DevToolsLogLevel.Warning, "warn msg", source: "App");
                Dispatcher.UIThread.RunJobs();
                Assert.That(consoleTab.BadgeCount, Is.Zero);

                session.LogCollector.Log(DevToolsLogLevel.Error, "error msg", source: "App");
                session.LogCollector.Log(DevToolsLogLevel.Fatal, "fatal msg", source: "App");
                Dispatcher.UIThread.RunJobs();
                Assert.That(consoleTab.BadgeCount, Is.EqualTo(2));

                window.ViewModel.SelectView(DevToolsViewKind.Console);
                Dispatcher.UIThread.RunJobs();
                Assert.That(consoleTab.BadgeCount, Is.Zero);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void ConsoleLogDetail_ParsesEnglishAndChineseStackTraceLinks()
    {
        const string trace = """
            System.InvalidOperationException: Boom
               at Demo.Views.MainView.OnClick() in E:\Source\Demo\Views\MainView.axaml.cs:line 42
               在 Demo.Core.Worker.Run() 位置 E:\Source\Demo\Core\Worker.cs:行号 108
               at External.Library.Method()
            """;

        SourceLocation? opened = null;
        var nav = new FakeSourceNav(loc => opened = loc);
        var lines = ConsoleLogDetailViewModel.ParseExceptionLines(trace, nav);

        Assert.That(lines, Has.Count.EqualTo(4));
        Assert.Multiple(() =>
        {
            Assert.That(lines[0].HasSourceLink, Is.False);
            Assert.That(lines[1].HasSourceLink, Is.True);
            Assert.That(lines[1].SourceDisplayText, Is.EqualTo("MainView.axaml.cs:42"));
            Assert.That(lines[2].HasSourceLink, Is.True);
            Assert.That(lines[2].SourceDisplayText, Is.EqualTo("Worker.cs:108"));
            Assert.That(lines[3].HasSourceLink, Is.False);
        });

        lines[1].OpenSourceCommand?.Execute(null);
        Assert.That(opened?.LineNumber, Is.EqualTo(42));
        Assert.That(opened?.FilePath, Is.EqualTo(@"E:\Source\Demo\Views\MainView.axaml.cs"));

        lines[2].OpenSourceCommand?.Execute(null);
        Assert.That(opened?.LineNumber, Is.EqualTo(108));
    }

    [Test]
    public void ElementTreeNode_DimsHiddenAndZeroOpacityVisuals_AndUpdatesLive()
    {
        AvaloniaTestFixture.RunWithSession(session =>
        {
            var hiddenBtn = new Button { Name = "HiddenBtn", IsVisible = false };
            var ghostText = new TextBlock { Name = "GhostText", Opacity = 0.0 };

            using var hiddenNode = new ElementTreeNode(hiddenBtn, null, ElementsTreeMode.Hybrid, session.RootRegistry);
            using var ghostNode = new ElementTreeNode(ghostText, null, ElementsTreeMode.Hybrid, session.RootRegistry);

            Assert.Multiple(() =>
            {
                Assert.That(hiddenNode.IsEffectivelyHidden, Is.True);
                Assert.That(hiddenNode.VisibilityBadgeText, Is.EqualTo("hidden"));
                Assert.That(hiddenNode.HasVisibilityBadge, Is.True);
                Assert.That(hiddenNode.LabelOpacity, Is.EqualTo(0.45).Within(0.01));

                Assert.That(ghostNode.IsEffectivelyHidden, Is.True);
                Assert.That(ghostNode.VisibilityBadgeText, Is.EqualTo("opacity:0"));
                Assert.That(ghostNode.LabelOpacity, Is.EqualTo(0.45).Within(0.01));
            });

            hiddenBtn.IsVisible = true;
            ghostText.Opacity = 1.0;
            Assert.Multiple(() =>
            {
                Assert.That(hiddenNode.IsEffectivelyHidden, Is.False);
                Assert.That(hiddenNode.HasVisibilityBadge, Is.False);
                Assert.That(hiddenNode.LabelOpacity, Is.EqualTo(1.0).Within(0.01));
                Assert.That(ghostNode.IsEffectivelyHidden, Is.False);
                Assert.That(ghostNode.HasVisibilityBadge, Is.False);
            });
        });
    }

    [Test]
    public void ChangesCard_UsesRoundedClipBorder_AlignedFourButtonActions_AndCollapsedCountText()
    {
        AvaloniaTestFixture.RunWithSession(session =>
        {
            var card = new Border { Name = "MainCard", Width = 120, Height = 60, Background = Brushes.SlateBlue };
            var hostWindow = new Window { Width = 360, Height = 200, Content = card };
            hostWindow.Show();
            Flush(hostWindow);

            card.Background = Brushes.Teal;
            session.ChangeLedger.RecordMutation(new PropertyMutationRecord(
                card,
                "Border#MainCard.Background",
                nameof(Border.Background),
                Border.BackgroundProperty,
                Brushes.SlateBlue,
                Brushes.Teal,
                DateTimeOffset.Now,
                RootTarget: card,
                OldPriority: BindingPriority.LocalValue,
                HadLocalValue: true));

            var devWindow = new DevToolsWindow(session) { Width = 1100, Height = 560 };
            devWindow.Show();
            try
            {
                devWindow.ViewModel.SelectView(DevToolsViewKind.Changes);
                Flush(devWindow);

                var changesView = devWindow.GetVisualDescendants().OfType<ChangesView>().First();
                var groupVm = devWindow.ViewModel.Changes.Groups.Single();
                var singleText = groupVm.CollapsedCountText;

                var cardBorder = changesView.GetVisualDescendants().OfType<Border>()
                    .First(b => b.Classes.Contains("dev-change-card"));
                var clipBorder = cardBorder.GetVisualDescendants().OfType<RoundedClipBorder>().FirstOrDefault();
                var header = cardBorder.GetVisualDescendants().OfType<Border>()
                    .First(b => b.Classes.Contains("dev-change-card-header"));
                var headerActions = header.GetVisualDescendants().OfType<StackPanel>()
                    .First(sp => DockPanel.GetDock(sp) == Dock.Right);
                var collapsedPill = header.GetVisualDescendants().OfType<Border>()
                    .First(b => b.Classes.Contains("dev-pill") && !b.Classes.Contains("warn"));
                var titleBlock = header.GetVisualDescendants().OfType<TextBlock>()
                    .First(tb => tb.Text == groupVm.Title);
                var sourceLinkBtn = header.GetVisualDescendants().OfType<Button>()
                    .First(b => b.Classes.Contains("dev-link-btn"));
                var row = cardBorder.GetVisualDescendants().OfType<Border>()
                    .First(b => b.Classes.Contains("dev-change-row"));
                var rowActions = row.GetVisualDescendants().OfType<StackPanel>()
                    .First(sp => Grid.GetColumn(sp) == 2);

                var expandedTitleX = titleBlock.TranslatePoint(default, header)?.X ?? double.NaN;
                var expandedLinkX = sourceLinkBtn.TranslatePoint(default, header)?.X ?? double.NaN;
                var expandedActionsX = headerActions.TranslatePoint(default, header)?.X ?? double.NaN;

                groupVm.IsExpanded = false;
                Flush(devWindow);
                var collapsedPillVisible = collapsedPill.IsVisible;
                var collapsedTitleX = titleBlock.TranslatePoint(default, header)?.X ?? double.NaN;
                var collapsedLinkX = sourceLinkBtn.TranslatePoint(default, header)?.X ?? double.NaN;
                var collapsedActionsX = headerActions.TranslatePoint(default, header)?.X ?? double.NaN;

                groupVm.IsExpanded = true;
                Flush(devWindow);

                card.Opacity = 0.5;
                session.ChangeLedger.RecordMutation(new PropertyMutationRecord(
                    card,
                    "Border#MainCard.Opacity",
                    nameof(Border.Opacity),
                    Visual.OpacityProperty,
                    1.0,
                    0.5,
                    DateTimeOffset.Now,
                    RootTarget: card,
                    OldPriority: BindingPriority.LocalValue,
                    HadLocalValue: true));
                Flush(devWindow);
                var multiText = devWindow.ViewModel.Changes.Groups.Single().CollapsedCountText;

                Assert.Multiple(() =>
                {
                    Assert.That(singleText, Is.EqualTo("1 change"));
                    Assert.That(multiText, Is.EqualTo("2 changes"));
                    Assert.That(clipBorder, Is.Not.Null);
                    Assert.That(clipBorder?.CornerRadius, Is.EqualTo(new CornerRadius(6)));
                    Assert.That(headerActions.Children.OfType<Button>().Count(), Is.EqualTo(4));
                    Assert.That(rowActions.Children.OfType<Button>().Count(), Is.EqualTo(4));
                    Assert.That(DockPanel.GetDock(collapsedPill), Is.EqualTo(Dock.Right));
                    Assert.That(collapsedPillVisible, Is.True);
                    Assert.That(collapsedTitleX, Is.EqualTo(expandedTitleX).Within(0.01));
                    Assert.That(collapsedLinkX, Is.EqualTo(expandedLinkX).Within(0.01));
                    Assert.That(collapsedActionsX, Is.EqualTo(expandedActionsX).Within(0.01));
                });
            }
            finally
            {
                devWindow.Close();
                hostWindow.Close();
            }
        });
    }

    [Test]
    public void CaptureWave4B1Screenshots_WhenEnvVarSet()
    {
        var outputDir = Environment.GetEnvironmentVariable("ODT_CAPTURE_WAVE4B1");
        if (string.IsNullOrWhiteSpace(outputDir))
        {
            return;
        }

        Directory.CreateDirectory(outputDir);
        AvaloniaTestFixture.RunWithSession(session =>
        {
            session.Settings.Theme = DevToolsThemePreference.Dark;
            session.Settings.Density = DevToolsDensity.Compact;

            var card = new Border { Name = "MainCard", Width = 120, Height = 60, Background = Brushes.SlateBlue };
            var hiddenBtn = new Button { Name = "HiddenBtn", Content = "Hidden", IsVisible = false };
            var ghostText = new TextBlock { Name = "GhostText", Text = "Zero Opacity", Opacity = 0.0 };
            var host = new StackPanel { Children = { card, hiddenBtn, ghostText } };
            var hostWindow = new Window { Width = 360, Height = 200, Content = host };
            hostWindow.Show();
            Flush(hostWindow);

            card.Background = Brushes.Teal;
            session.ChangeLedger.RecordMutation(new PropertyMutationRecord(
                card,
                "Border#MainCard.Background",
                nameof(Border.Background),
                Border.BackgroundProperty,
                Brushes.SlateBlue,
                Brushes.Teal,
                DateTimeOffset.Now,
                RootTarget: card,
                OldPriority: BindingPriority.LocalValue,
                HadLocalValue: true));

            var sampleSourceFile = Path.Combine(outputDir, "MainView.axaml.cs");
            var sampleEngineFile = Path.Combine(outputDir, "Engine.cs");
            File.WriteAllText(sampleSourceFile, "// sample");
            File.WriteAllText(sampleEngineFile, "// sample");
            var devWindow = new DevToolsWindow(session) { Width = 1100, Height = 560 };
            devWindow.Show();
            try
            {
                // 1. Elements tab with hidden/opacity:0 badges, Console red unread badge, and Toast with Undo
                session.LogCollector.SetDevToolsWindowOpen(true);
                session.LogCollector.Log(
                    DevToolsLogLevel.Error,
                    "Failed to apply layout update",
                    source: "DemoApp",
                    exception: new SyntheticStackException(
                        "Invalid layout state",
                        $"   at DemoApp.Views.MainView.OnClick() in {sampleSourceFile}:line 42\n   at DemoApp.Core.Engine.Step() in {sampleEngineFile}:line 108"));

                devWindow.ViewModel.SelectView(DevToolsViewKind.Elements);
                Flush(devWindow);
                devWindow.ViewModel.Elements.SelectTarget(hiddenBtn);
                session.ToastService.Show(
                    "Reverted 1 live change.",
                    DevToolsToastSeverity.Info,
                    TimeSpan.Zero,
                    actionLabel: "Undo",
                    action: static () => { });
                Flush(devWindow);
                SaveWindowPng(devWindow, Path.Combine(outputDir, "wave4b1_after_toast_badge_hidden.png"));

                // 2. Changes tab showing row-level Locate button
                session.ToastService.Clear();
                devWindow.ViewModel.SelectView(DevToolsViewKind.Changes);
                Flush(devWindow);
                SaveWindowPng(devWindow, Path.Combine(outputDir, "wave4b1_after_changes_row_locate.png"));

                // 3. Console tab expanded error entry showing clickable file.cs:line links
                devWindow.ViewModel.SelectView(DevToolsViewKind.Console);
                Flush(devWindow);
                devWindow.ViewModel.Console.SyncNow();
                Flush(devWindow);
                var errorRow = devWindow.ViewModel.Console.Rows.FirstOrDefault(r => r.HasException);
                if (errorRow is not null)
                {
                    errorRow.IsExpanded = true;
                }

                Flush(devWindow);
                SaveWindowPng(devWindow, Path.Combine(outputDir, "wave4b1_after_console_stacktrace.png"));
            }
            finally
            {
                devWindow.Close();
                hostWindow.Close();
                File.Delete(sampleSourceFile);
                File.Delete(sampleEngineFile);
            }
        });
    }

    private sealed class FakeSourceNav(Action<SourceLocation> onOpen) : ISourceNavigationService
    {
        public ExternalEditorKind DetectedEditor => ExternalEditorKind.Rider;

        public string DetectedEditorDisplayName => "JetBrains Rider";

        public bool CanOpen(SourceLocation? location) => location is not null;

        public string GetOpenActionLabel(SourceLocation location) => $"Open {location.DisplayText}";

        public SourceNavigationResult Open(SourceLocation location)
        {
            onOpen(location);
            return new SourceNavigationResult(true, LaunchedTarget: "Fake");
        }
    }

    private static void SaveWindowPng(Window window, string path)
    {
        var size = new PixelSize(
            Math.Max(1, (int)Math.Ceiling(window.Bounds.Width)),
            Math.Max(1, (int)Math.Ceiling(window.Bounds.Height)));
        using var bitmap = new RenderTargetBitmap(size, new Vector(96, 96));
        bitmap.Render(window);
        bitmap.Save(path);
    }

    private static void Flush(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }
}
