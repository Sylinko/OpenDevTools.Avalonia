using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Markup.Xaml.Diagnostics;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenDevTools.Avalonia.Inspection.Properties;
using OpenDevTools.Avalonia.Internals;
using OpenDevTools.Avalonia.Services;
using OpenDevTools.Avalonia.Services.Changes;
using OpenDevTools.Avalonia.Services.SourceMapping;
using OpenDevTools.Avalonia.Views;
using OpenDevTools.Avalonia.Views.Changes;

namespace OpenDevTools.Avalonia.Tests.Views;

[TestFixture]
public class ChangesViewTests
{
    [Test]
    public void ChangesViewModel_GroupsFiltersTogglesDoneClearsWithoutRevertingAndLocatesElement()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var app = Application.Current;
            Assert.That(app, Is.Not.Null);
            if (app is null)
            {
                return;
            }

            var tempFile = Path.Combine(Path.GetTempPath(), $"cd_changes_vm_{Guid.NewGuid():N}.axaml");
            File.WriteAllText(
                tempFile,
                """
                <UserControl xmlns="https://github.com/avaloniaui">
                  <StackPanel Spacing="8">
                    <Border x:Name="Card"
                            Padding="8"
                            Background="{DynamicResource CardBgBrush}"
                            Classes="card">
                      <TextBlock Text="Hello" />
                    </Border>
                    <Border Padding="4" CornerRadius="4" />
                  </StackPanel>
                </UserControl>
                """);

            try
            {
                var cardSource = new SourceLocation(tempFile, new Uri(tempFile), 3, 5, SourceOriginKind.Xaml);
                var itemSource = new SourceLocation(tempFile, new Uri(tempFile), 8, 5, SourceOriginKind.Xaml);

                using var session = new DevToolsSession(app, new DevToolsOptions { PersistSettings = false });
                var card = new Border
                {
                    Name = "Card",
                    Padding = new Thickness(8),
                    Background = new SolidColorBrush(Color.FromRgb(0x28, 0x28, 0x28)),
                };
                card.Classes.Add("card");
                var hostItemA = new Border { Padding = new Thickness(4) };
                var hostItemB = new Border { Padding = new Thickness(4) };

                // Attach deterministic XAML source info via direct ledger entries with fake sources on parent stack.
                var root = new StackPanel { Children = { card, hostItemA, hostItemB } };
                var hostWindow = new Window { Width = 400, Height = 300, Content = root };
                hostWindow.Show();

                object? locatedTarget = null;
                using var vm = new ChangesViewModel(session, () => null, target => locatedTarget = target);

                try
                {
                    Dispatcher.UIThread.RunJobs();
                    // Populate ledger entries using realistic values & a custom-located session.
                    using var isolatedSession = new DevToolsSession(app, new DevToolsOptions { PersistSettings = false });
                    var isolatedLedger = new DevToolsChangeLedger(new FakeSourceLocator(target =>
                    {
                        if (ReferenceEquals(target, card))
                        {
                            return cardSource;
                        }

                        if (ReferenceEquals(target, hostItemA) || ReferenceEquals(target, hostItemB))
                        {
                            return itemSource;
                        }

                        return null;
                    }));

                    isolatedLedger.RecordMutation(new PropertyMutationRecord(
                        card, "Border#Card.Background", nameof(Border.Background), Border.BackgroundProperty,
                        new SolidColorBrush(Color.FromRgb(0x28, 0x28, 0x28)),
                        new SolidColorBrush(Color.FromRgb(0x1E, 0x29, 0x3B)),
                        DateTimeOffset.Now, RootTarget: card, OldPriority: BindingPriority.Style, HadLocalValue: false));
                    card.Padding = new Thickness(12, 8);
                    isolatedLedger.RecordMutation(new PropertyMutationRecord(
                        card, "Border#Card.Padding", nameof(Border.Padding), Border.PaddingProperty,
                        new Thickness(8), new Thickness(12, 8),
                        DateTimeOffset.Now, RootTarget: card, OldPriority: BindingPriority.LocalValue, HadLocalValue: true));
                    isolatedLedger.RecordMutation(new PropertyMutationRecord(
                        hostItemA, "Border.Padding", nameof(Border.Padding), Border.PaddingProperty,
                        new Thickness(4), new Thickness(10), DateTimeOffset.Now, RootTarget: hostItemA));
                    isolatedLedger.RecordMutation(new PropertyMutationRecord(
                        hostItemB, "Border.Padding", nameof(Border.Padding), Border.PaddingProperty,
                        new Thickness(4), new Thickness(14), DateTimeOffset.Now, RootTarget: hostItemB));

                    // Verify live session VM also supports full workflow via session.ChangeLedger.
                    session.ChangeLedger.RecordMutation(new PropertyMutationRecord(
                        card, "Border#Card.Padding", nameof(Border.Padding), Border.PaddingProperty,
                        new Thickness(8), new Thickness(12, 8),
                        DateTimeOffset.Now, RootTarget: card, OldPriority: BindingPriority.LocalValue, HadLocalValue: true));

                    Assert.Multiple(() =>
                    {
                        Assert.That(vm.HasAnyChanges, Is.True);
                        Assert.That(vm.Groups.Count, Is.EqualTo(1));
                        Assert.That(vm.PendingCount, Is.EqualTo(1));
                        Assert.That(vm.DoneCount, Is.EqualTo(0));
                        Assert.That(vm.SelectedExportCount, Is.EqualTo(1));
                        Assert.That(vm.AiPromptText, Does.StartWith("# OpenDevTools Runtime Changes"));
                        Assert.That(vm.AiPromptText, Does.Contain("The following temporary runtime UI changes were recorded in Avalonia DevTools during inspection:"));
                    });

                    // Optional user note updates prompt live (debounced) while staying neutral.
                    vm.PromptUserNote = "Dark theme only.";
                    vm.FlushPendingPreviewRefresh();
                    Assert.That(vm.AiPromptText, Does.Contain("> Note: Dark theme only."));

                    // Toggle Done marks Applied, unchecks export, keeps live value intact.
                    var item = vm.Groups[0].Items[0];
                    item.ToggleDoneCommand.Execute(null);
                    Assert.Multiple(() =>
                    {
                        Assert.That(vm.PendingCount, Is.EqualTo(0));
                        Assert.That(vm.DoneCount, Is.EqualTo(1));
                        Assert.That(vm.SelectedExportCount, Is.EqualTo(0));
                        Assert.That(card.Padding, Is.EqualTo(new Thickness(12, 8)));
                        Assert.That(vm.AiPromptText, Is.Empty);
                    });

                    // ShowDone filters out applied entry; ClearDone removes ledger entry without reverting live value.
                    Assert.That(vm.HasCustomFilterOptions, Is.False);
                    vm.ShowDone = false;
                    Assert.That(vm.HasCustomFilterOptions, Is.True);
                    Assert.That(vm.HasVisibleGroups, Is.False);
                    vm.ClearDoneCommand.Execute(null);
                    Assert.Multiple(() =>
                    {
                        Assert.That(vm.HasAnyChanges, Is.False);
                        Assert.That(card.Padding, Is.EqualTo(new Thickness(12, 8)));
                    });

                    // Locate element callback works on alive target.
                    session.ChangeLedger.RecordMutation(new PropertyMutationRecord(
                        card, "Border#Card.Opacity", nameof(Border.Opacity), Visual.OpacityProperty,
                        1.0, 0.75, DateTimeOffset.Now, RootTarget: card));
                    vm.ShowDone = true;
                    vm.ShowPending = false;
                    Assert.That(vm.HasVisibleGroups, Is.False);
                    vm.ShowPending = true;
                    vm.Groups[0].LocateElementCommand.Execute(null);
                    Assert.That(locatedTarget, Is.SameAs(card));

                    // Verify grouping switch (ByFile) and search filter.
                    vm.GroupMode = ChangesGroupMode.ByFile;
                    Assert.That(vm.Groups.Count, Is.EqualTo(1));
                    Assert.That(vm.Groups[0].Items[0].ShowElementLabel, Is.True);

                    vm.Filter.FilterText = "nonexistent-prop";
                    Assert.That(vm.HasVisibleGroups, Is.False);
                    vm.Filter.FilterText = "Opacity";
                    Assert.That(vm.HasVisibleGroups, Is.True);

                    // Verify conflict & markup warning badges directly on ChangeItemViewModel via ChangeExportService.
                    var conflicts = isolatedSession.ChangeExportService.DetectConflicts(isolatedLedger.Entries);
                    var cardBgEntry = isolatedLedger.Entries[0];
                    var markupPeek = isolatedSession.ChangeExportService.PeekSourceAttribute(cardBgEntry);
                    var itemVm = new ChangeItemViewModel(
                        cardBgEntry,
                        showElementLabel: false,
                        conflictGroup: null,
                        markupPeek,
                        isolatedLedger,
                        isolatedSession.ChangeExportService,
                        (_, _) => { },
                        _ => { },
                        () => { },
                        (_, _) => { });
                    Assert.Multiple(() =>
                    {
                        Assert.That(conflicts.Count, Is.EqualTo(2));
                        Assert.That(itemVm.HasMarkupWarning, Is.True);
                        Assert.That(itemVm.MarkupWarningToolTip, Does.Contain("{DynamicResource CardBgBrush}"));
                        Assert.That(itemVm.OriginLabel, Is.EqualTo("Style"));
                        Assert.That(itemVm.HasOldColorSwatch, Is.True);
                        Assert.That(itemVm.HasNewColorSwatch, Is.True);
                    });
                }
                finally
                {
                    hostWindow.Close();
                }
            }
            finally
            {
                if (File.Exists(tempFile))
                {
                    File.Delete(tempFile);
                }
            }
        });
    }

    [Test]
    public void ChangesView_RendersRichSessionWithSwatchesBadgesAndAllPreviewTabs()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var app = Application.Current;
            Assert.That(app, Is.Not.Null);
            if (app is null)
            {
                return;
            }

            var tempFile = Path.Combine(Path.GetTempPath(), $"cd_changes_view_{Guid.NewGuid():N}.axaml");
            File.WriteAllText(
                tempFile,
                """
                <UserControl xmlns="https://github.com/avaloniaui">
                  <StackPanel Spacing="12" Margin="16">
                    <Border x:Name="Card"
                            Padding="8"
                            CornerRadius="6"
                            Background="{DynamicResource CardBgBrush}"
                            Classes="card">
                      <StackPanel Spacing="6">
                        <TextBlock Text="Document Summary" FontWeight="SemiBold" />
                        <Button x:Name="SaveBtn" Content="Save" />
                      </StackPanel>
                    </Border>
                    <Border Padding="6" CornerRadius="4" Background="#FF24262B" />
                  </StackPanel>
                </UserControl>
                """);

            try
            {
                var card = new Border
                {
                    Name = "Card",
                    Padding = new Thickness(8),
                    CornerRadius = new CornerRadius(6),
                    Background = new SolidColorBrush(Color.FromRgb(0x28, 0x2A, 0x2E)),
                };
                card.Classes.Add("card");
                var dynamicChild = new TextBlock { Text = "Generated Badge", FontSize = 11 };
                var itemA = new Border { DataContext = new SampleCardVm(), Padding = new Thickness(6) };
                var itemB = new Border { DataContext = new SampleCardVm(), Padding = new Thickness(6) };
                var container = new StackPanel { Children = { card, itemA, itemB } };

                XamlSourceInfo.SetXamlSourceInfo(card, new XamlSourceInfo(3, 5, tempFile));
                XamlSourceInfo.SetXamlSourceInfo(itemA, new XamlSourceInfo(13, 5, tempFile));
                XamlSourceInfo.SetXamlSourceInfo(itemB, new XamlSourceInfo(13, 5, tempFile));

                var hostWindow = new Window { Width = 500, Height = 300, Content = container };
                hostWindow.Show();

                using var session = new DevToolsSession(app, new DevToolsOptions
                {
                    PersistSettings = false,
                    LaunchView = DevToolsViewKind.Changes,
                    ThemeVariant = ThemeVariant.Dark,
                });

                var devWindow = new DevToolsWindow(session)
                {
                    Width = 1180,
                    Height = 720,
                };
                devWindow.Show();

                try
                {
                    Dispatcher.UIThread.RunJobs();

                    // Populate realistic edits across multiple scenarios.
                    session.ChangeLedger.RecordMutation(new PropertyMutationRecord(
                        card, "Border#Card.Background", nameof(Border.Background), Border.BackgroundProperty,
                        new SolidColorBrush(Color.FromRgb(0x28, 0x2A, 0x2E)),
                        new SolidColorBrush(Color.FromArgb(0xD9, 0x1E, 0x29, 0x3B)),
                        DateTimeOffset.Now, RootTarget: card, OldPriority: BindingPriority.Style, HadLocalValue: false));
                    session.ChangeLedger.RecordMutation(new PropertyMutationRecord(
                        card, "Border#Card.Padding", nameof(Border.Padding), Border.PaddingProperty,
                        new Thickness(8), new Thickness(14, 10),
                        DateTimeOffset.Now, RootTarget: card, OldPriority: BindingPriority.LocalValue, HadLocalValue: true));
                    session.ChangeLedger.RecordMutation(new PropertyMutationRecord(
                        card, "Border#Card.FontFamily", "FontFamily", TextBlock.FontFamilyProperty,
                        new FontFamily("compositefont:fonts:Inter#Inter, $Default#Inter, $Default"),
                        new FontFamily("Cascadia Mono, Consolas, Menlo, monospace"),
                        DateTimeOffset.Now, RootTarget: card, OldPriority: BindingPriority.Inherited, HadLocalValue: false));
                    card.Classes.Add("elevated");
                    session.ChangeLedger.RecordMutation(new PropertyMutationRecord(
                        card, "Border#Card.Classes.elevated", "elevated", null,
                        false, true, DateTimeOffset.Now, RootTarget: card,
                        EntryKind: PropertyEntryKind.ClrProperty, MutationKind: PropertyMutationKind.StyleClassAdd));

                    var cornerEntry = new PropertyMutationRecord(
                        card, "Border#Card.CornerRadius", nameof(Border.CornerRadius), Border.CornerRadiusProperty,
                        new CornerRadius(6), new CornerRadius(10),
                        DateTimeOffset.Now, RootTarget: card, OldPriority: BindingPriority.LocalValue, HadLocalValue: true);
                    session.ChangeLedger.RecordMutation(cornerEntry);
                    var cornerItem = session.ChangeLedger.Entries.First(e => e.PropertyName == nameof(Border.CornerRadius));
                    session.ChangeLedger.MarkApplied([cornerItem.Id]);

                    // Dynamic child with no direct XAML source (inherits ancestor source via Card? Attach inside panel).
                    card.Child = dynamicChild;
                    session.ChangeLedger.RecordMutation(new PropertyMutationRecord(
                        dynamicChild, "TextBlock.Opacity", nameof(TextBlock.Opacity), Visual.OpacityProperty,
                        1.0, 0.72, DateTimeOffset.Now, RootTarget: dynamicChild, OldPriority: BindingPriority.Unset));

                    // Conflicting template instances on line 13.
                    session.ChangeLedger.RecordMutation(new PropertyMutationRecord(
                        itemA, "Border.Padding", nameof(Border.Padding), Border.PaddingProperty,
                        new Thickness(6), new Thickness(10), DateTimeOffset.Now, RootTarget: itemA));
                    session.ChangeLedger.RecordMutation(new PropertyMutationRecord(
                        itemB, "Border.Padding", nameof(Border.Padding), Border.PaddingProperty,
                        new Thickness(6), new Thickness(16), DateTimeOffset.Now, RootTarget: itemB));

                    var changesVm = devWindow.ViewModel.Changes;
                    changesVm.PromptUserNote = "Prefer updating the shared card style if appropriate.";

                    devWindow.UpdateLayout();
                    Dispatcher.UIThread.RunJobs();

                    var changesView = devWindow.GetVisualDescendants().OfType<ChangesView>().First();
                    var cards = changesView.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("dev-change-card")).ToList();
                    var rows = changesView.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("dev-change-row")).ToList();
                    var changesTab = devWindow.ViewModel.Tabs.First(t => t.Kind == DevToolsViewKind.Changes);

                    Assert.Multiple(() =>
                    {
                        Assert.That(cards.Count, Is.EqualTo(4));
                        Assert.That(rows.Count, Is.EqualTo(8));
                        Assert.That(changesVm.ConflictCount, Is.EqualTo(1));
                        Assert.That(changesVm.PendingCount, Is.EqualTo(7));
                        Assert.That(changesVm.DoneCount, Is.EqualTo(1));
                        Assert.That(changesTab.BadgeCount, Is.EqualTo(7));
                        Assert.That(changesVm.SummaryText, Does.Not.Contain("·"));
                        Assert.That(changesVm.SummaryText, Does.Not.Contain("selected"));
                        Assert.That(changesVm.SummaryText, Is.EqualTo("7 pending, 1 done, 1 conflict"));
                        Assert.That(changesVm.HasSourceLines, Is.True);
                        Assert.That(changesVm.SourceLines.Any(l => l.IsTargetLine), Is.True);

                        // Group checkbox is indeterminate (null) when mixing selected pending and unselected done items.
                        var cardGroup = changesVm.Groups[0];
                        var doneItem = cardGroup.Items.First(i => i.IsDone);
                        var pendingItem = cardGroup.Items.First(i => !i.IsDone);
                        Assert.That(cardGroup.IsGroupSelected, Is.Null);
                        Assert.That(doneItem.PropertyTextDecorations, Is.EqualTo(TextDecorations.Strikethrough));
                        Assert.That(pendingItem.PropertyTextDecorations, Is.Null);

                        // Header CheckBox aligns vertically with row CheckBoxes.
                        var firstCard = cards[0];
                        var header = firstCard.GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("dev-change-card-header"));
                        var headerCheck = header.GetVisualDescendants().OfType<CheckBox>().First();
                        Assert.That(headerCheck.IsChecked, Is.Null);
                        var firstRowCheck = rows[0].GetVisualDescendants().OfType<CheckBox>().First();
                        var headerCheckLeft = headerCheck.TranslatePoint(default, changesView)?.X ?? -1;
                        var rowCheckLeft = firstRowCheck.TranslatePoint(default, changesView)?.X ?? -2;
                        Assert.That(rowCheckLeft, Is.EqualTo(headerCheckLeft).Within(0.5));

                        // Long Old value trims cleanly and never overlaps the arrow separator.
                        var fontRow = rows.First(r => r.DataContext is ChangeItemViewModel { PropertyDisplayName: "FontFamily" });
                        var valueGrid = fontRow.GetVisualDescendants().OfType<Grid>()
                            .First(g => g.ColumnDefinitions.Count == 3 && g.Children.OfType<TextBlock>().Any(t => t.Text == "→"));
                        var oldText = valueGrid.GetVisualDescendants().OfType<TextBlock>()
                            .First(t => t.Text?.StartsWith("compositefont:", StringComparison.Ordinal) == true);
                        var arrowText = valueGrid.Children.OfType<TextBlock>().First(t => t.Text == "→");
                        var oldRight = oldText.TranslatePoint(new Point(oldText.Bounds.Width, 0), changesView)?.X ?? 9999;
                        var arrowLeft = arrowText.TranslatePoint(default, changesView)?.X ?? -1;
                        Assert.That(oldRight, Is.LessThanOrEqualTo(arrowLeft + 0.5));

                        // Left and right pane headers share the top edge and height, and toolbar aligns with card edges.
                        var leftHeader = changesView.GetVisualDescendants().OfType<Border>().First(b => b.Name == "LeftPaneHeader");
                        var rightHeader = changesView.GetVisualDescendants().OfType<Border>().First(b => b.Name == "RightPaneHeader");
                        var groupControl = leftHeader.GetVisualDescendants().OfType<global::OpenDevTools.Avalonia.Controls.SegmentedControl>().First(c => c.Name == "GroupModeControl");
                        var moreBtn = leftHeader.GetVisualDescendants().OfType<Button>().First(b => b.Name == "MoreActionsButton");
                        Assert.That(leftHeader.TranslatePoint(default, changesView)?.Y ?? -1, Is.EqualTo(0).Within(0.5));
                        Assert.That(rightHeader.TranslatePoint(default, changesView)?.Y ?? -1, Is.EqualTo(0).Within(0.5));
                        Assert.That(leftHeader.Bounds.Height, Is.EqualTo(rightHeader.Bounds.Height).Within(0.5));
                        Assert.That(groupControl.TranslatePoint(default, changesView)?.X ?? -1,
                            Is.EqualTo(firstCard.TranslatePoint(default, changesView)?.X ?? -2).Within(0.5));
                        Assert.That(moreBtn.TranslatePoint(new Point(moreBtn.Bounds.Width, 0), changesView)?.X ?? -1,
                            Is.EqualTo(firstCard.TranslatePoint(new Point(firstCard.Bounds.Width, 0), changesView)?.X ?? -2).Within(1.5));

                        // Filter options button uses MenuFlyout with CheckBox MenuItems that stay open on click.
                        var filterBtn = leftHeader.GetVisualDescendants().OfType<Button>()
                            .First(b => ToolTip.GetTip(b) as string == "Filter options");
                        Assert.That(filterBtn.Flyout, Is.TypeOf<MenuFlyout>());
                        var menuItems = (filterBtn.Flyout as MenuFlyout)?.Items.OfType<MenuItem>().ToList() ?? [];
                        Assert.That(menuItems.Count, Is.EqualTo(4));
                        Assert.That(menuItems.All(m => m.ToggleType == MenuItemToggleType.CheckBox && m.StaysOpenOnClick), Is.True);
                    });

                    // Verify MenuItem ControlTheme renders PART_ToggleCheckBox visibly and mirrors IsChecked in the live MenuFlyout.
                    var filterButton = changesView.GetVisualDescendants().OfType<Button>()
                        .First(b => ToolTip.GetTip(b) as string == "Filter options");
                    var filterFlyout = filterButton.Flyout as MenuFlyout;
                    Assert.That(filterFlyout, Is.Not.Null);
                    filterFlyout?.ShowAt(filterButton);
                    try
                    {
                        Dispatcher.UIThread.RunJobs();
                        var pendingMenuItem = filterFlyout?.Items.OfType<MenuItem>().First(m => m.Header as string == "Show pending");
                        Assert.That(pendingMenuItem, Is.Not.Null);
                        pendingMenuItem?.UpdateLayout();
                        var toggleCheck = pendingMenuItem?.GetVisualDescendants().OfType<CheckBox>()
                            .FirstOrDefault(c => c.Name == "PART_ToggleCheckBox");
                        Assert.That(toggleCheck, Is.Not.Null);
                        Assert.Multiple(() =>
                        {
                            Assert.That(toggleCheck?.IsVisible, Is.True);
                            Assert.That(toggleCheck?.IsChecked, Is.True);
                        });

                        changesVm.ShowPending = false;
                        Dispatcher.UIThread.RunJobs();
                        Assert.That(toggleCheck?.IsChecked, Is.False);
                        changesVm.ShowPending = true;
                        Dispatcher.UIThread.RunJobs();
                    }
                    finally
                    {
                        filterFlyout?.Hide();
                    }

                    var screenshotDir = Environment.GetEnvironmentVariable("DEVTOOLS_SCREENSHOT_DIR");
                    if (!string.IsNullOrEmpty(screenshotDir))
                    {
                        Directory.CreateDirectory(screenshotDir);
                        SaveScreenshot(devWindow, Path.Combine(screenshotDir, "changes_ai_dark.png"));

                        changesVm.PreviewTab = ChangesPreviewTab.Source;
                        devWindow.UpdateLayout();
                        Dispatcher.UIThread.RunJobs();
                        SaveScreenshot(devWindow, Path.Combine(screenshotDir, "changes_source_dark.png"));

                        changesVm.GroupMode = ChangesGroupMode.ByFile;
                        changesVm.PreviewTab = ChangesPreviewTab.AiPrompt;
                        devWindow.UpdateLayout();
                        Dispatcher.UIThread.RunJobs();
                        SaveScreenshot(devWindow, Path.Combine(screenshotDir, "changes_file_dark.png"));

                        changesVm.GroupMode = ChangesGroupMode.ByElement;
                        changesVm.PreviewTab = ChangesPreviewTab.Xaml;
                        devWindow.ViewModel.IsDarkTheme = false;
                        devWindow.UpdateLayout();
                        Dispatcher.UIThread.RunJobs();
                        SaveScreenshot(devWindow, Path.Combine(screenshotDir, "changes_light.png"));
                    }
                    else
                    {
                        changesVm.PreviewTab = ChangesPreviewTab.Source;
                        devWindow.UpdateLayout();
                        Dispatcher.UIThread.RunJobs();
                        changesVm.PreviewTab = ChangesPreviewTab.Xaml;
                        devWindow.UpdateLayout();
                        Dispatcher.UIThread.RunJobs();
                    }

                    // Verify File mode uses full path as single link without ":0" and no duplicate subtitle.
                    changesVm.GroupMode = ChangesGroupMode.ByFile;
                    devWindow.UpdateLayout();
                    Dispatcher.UIThread.RunJobs();
                    var fileGroup = changesVm.Groups[0];
                    Assert.Multiple(() =>
                    {
                        Assert.That(fileGroup.Title, Is.EqualTo(Path.GetFileName(tempFile)));
                        Assert.That(fileGroup.Subtitle, Is.Null);
                        Assert.That(fileGroup.SourceLinkText, Is.EqualTo(tempFile));
                        Assert.That(fileGroup.SourceLinkText, Does.Not.Contain(":0"));
                        Assert.That(fileGroup.SourceLocation?.DisplayText, Is.EqualTo(Path.GetFileName(tempFile)));
                        Assert.That(fileGroup.Items[0].ElementLabel, Does.Match(@":\d+$"));
                    });

                    // Clicking indeterminate group checkbox selects all items -> summary reflects 8/8 selected.
                    fileGroup.IsGroupSelected = true;
                    Assert.Multiple(() =>
                    {
                        Assert.That(fileGroup.IsGroupSelected, Is.True);
                        Assert.That(fileGroup.Items.All(i => i.IsSelectedForExport), Is.True);
                        Assert.That(changesVm.SummaryText, Does.StartWith("8/8 selected, "));
                    });

                    fileGroup.IsGroupSelected = false;
                    Assert.Multiple(() =>
                    {
                        Assert.That(fileGroup.IsGroupSelected, Is.False);
                        Assert.That(fileGroup.Items.All(i => !i.IsSelectedForExport), Is.True);
                    });

                    // ShowConflicts = false hides conflicting entries cleanly.
                    var totalBefore = changesVm.Groups.Sum(g => g.Items.Count);
                    changesVm.ShowConflicts = false;
                    Assert.That(changesVm.Groups.Sum(g => g.Items.Count), Is.EqualTo(totalBefore - 2));
                    changesVm.ShowConflicts = true;
                }
                finally
                {
                    devWindow.Close();
                    hostWindow.Close();
                }
            }
            finally
            {
                if (File.Exists(tempFile))
                {
                    File.Delete(tempFile);
                }
            }
        });
    }

    [Test]
    public void ChangesViewModel_DefersRefreshWhileInactiveAndFlushesOnActivation()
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
            try
            {
                using var session = new DevToolsSession(app, new DevToolsOptions { PersistSettings = false });
                using var changesVm = new ChangesViewModel(session, () => null, _ => { })
                {
                    IsViewActive = false,
                };

                var control = new Border { Width = 100 };
                session.ChangeLedger.RecordMutation(new PropertyMutationRecord(
                    Target: control,
                    PropertyPath: "Width",
                    PropertyName: "Width",
                    AvaloniaProperty: Border.WidthProperty,
                    OldValue: 100.0,
                    NewValue: 180.0,
                    Timestamp: DateTimeOffset.UtcNow));

                Assert.That(changesVm.Groups, Is.Empty);

                changesVm.IsViewActive = true;
                Assert.That(changesVm.Groups, Has.Count.EqualTo(1));
                Assert.That(changesVm.FocusedItem, Is.Not.Null);

                changesVm.Filter.FilterText = "no-such-change-xyz";
                Assert.Multiple(() =>
                {
                    Assert.That(changesVm.Groups, Is.Empty);
                    Assert.That(changesVm.FocusedItem, Is.Null);
                    Assert.That(changesVm.ActiveSourceLocation, Is.Null);
                    Assert.That(changesVm.SourceHeaderText, Is.EqualTo("No selection"));
                });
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

    private static void SaveScreenshot(Window window, string path)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        var size = new PixelSize(Math.Max(1, (int)Math.Ceiling(window.Bounds.Width)), Math.Max(1, (int)Math.Ceiling(window.Bounds.Height)));
        using var bitmap = new RenderTargetBitmap(size, new Vector(96, 96));
        bitmap.Render(window);
        bitmap.Save(path);
    }

    private sealed class FakeSourceLocator(Func<object, SourceLocation?> locate) : ISourceLocator
    {
        public SourceLocation? Locate(object target) => locate(target);

        public SourceLocation? LocateResource(IResourceDictionary dictionary, object key) => null;
    }

    private sealed class SampleCardVm;
}
