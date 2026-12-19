using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using ClassicDiagnostics.Avalonia.Controls;
using ClassicDiagnostics.Avalonia.Inspection.Properties;
using ClassicDiagnostics.Avalonia.Views.Elements.Properties;
using ClassicDiagnostics.Avalonia.Views.Elements.Properties.Editors;
using ClassicDiagnostics.Avalonia.Views.Elements.Properties.Editors.Flyouts;

namespace ClassicDiagnostics.Avalonia.Tests.Inspection;

[TestFixture]
public class EditorReversibilityTests
{
    private sealed class EffectTarget
    {
        public IBrush? Brush { get; set; }

        public ITransform? Transform { get; set; }

        public IEasing? Easing { get; set; }

        public IEffect? Effect { get; set; }

        public string? MultilineText { get; set; } = "Line1\nLine2";
    }

    private static (PropertiesExplorerViewModel Explorer, PropertyEntry Entry, PropertyEditorContext Context) CreateContext(
        object target,
        string propertyName)
    {
        var explorer = new PropertiesExplorerViewModel(
            target,
            target.GetType().Name,
            PropertyEditorRegistry.CreateDefault(),
            NullPropertyMutationRecorder.Instance,
            [],
            () => false);
        var entry = explorer.NavigationFrames[0].VisibleEntries.First(e => e.Name == propertyName);
        var context = new PropertyEditorContext(
            entry,
            explorer,
            () => { },
            v => (entry.TrySetValue(v, out var err), err));
        return (explorer, entry, context);
    }

    [Test]
    public void CommitTextBox_UnchangedFocusBlur_DoesNotCommitOrPromoteUnsetProperty()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var border = new Border();
            using var explorer = new PropertiesExplorerViewModel(
                border,
                "Border",
                PropertyEditorRegistry.CreateDefault(),
                NullPropertyMutationRecorder.Instance,
                [],
                () => false);
            var widthEntry = explorer.NavigationFrames[0].VisibleEntries.First(e => e.Name == nameof(Border.Width));
            Assert.That(widthEntry.Priority, Is.EqualTo(BindingPriority.Unset));

            var context = new PropertyEditorContext(
                widthEntry,
                explorer,
                () => { },
                v => (widthEntry.TrySetValue(v, out var err), err));
            var provider = explorer.EditorRegistry.Resolve(widthEntry);
            var box = (CommitTextBox)provider.CreateInlineEditor(context);

            var commitCount = 0;
            box.CommitRequested += (_, _) => commitCount++;

            // Simulate LostFocus without editing text.
            box.RaiseEvent(new FocusChangedEventArgs(InputElement.LostFocusEvent));
            Assert.That(commitCount, Is.EqualTo(0));
            Assert.That(widthEntry.Priority, Is.EqualTo(BindingPriority.Unset));

            // Stepping on NaN must be a safe no-op.
            Assert.That(box.CommittedText, Is.EqualTo("NaN"));
            box.RaiseEvent(new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = Key.Up,
            });
            Assert.That(widthEntry.Priority, Is.EqualTo(BindingPriority.Unset));
        });
    }

    [Test]
    public void PropertyEditSession_RevertRestoresUnsetPriorityForNonLocalProperty()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var border = new Border();
            var (explorer, entry, context) = CreateContext(border, nameof(Border.Opacity));
            using (explorer)
            {
                Assert.That(entry.Priority, Is.EqualTo(BindingPriority.Unset));

                var session = new PropertyEditSession(context);
                var (ok, _) = session.Commit(0.5);
                Assert.That(ok, Is.True);
                Assert.That(entry.Priority, Is.EqualTo(BindingPriority.LocalValue));
                Assert.That(border.Opacity, Is.EqualTo(0.5).Within(0.001));

                session.Revert();
                Assert.That(entry.Priority, Is.EqualTo(BindingPriority.Unset));
                Assert.That(border.Opacity, Is.EqualTo(1.0).Within(0.001));
                Assert.That(session.HasEdited, Is.False);
            }
        });
    }

    [Test]
    public void MultilineString_InlineBoxIsReadOnly_PreservingNewlines()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var target = new EffectTarget();
            var (explorer, _, context) = CreateContext(target, nameof(EffectTarget.MultilineText));
            using (explorer)
            {
                var provider = new StringAndUriPropertyEditorProvider();
                var box = (CommitTextBox)provider.CreateInlineEditor(context);
                var expandBtn = box.InnerRightContent as Button;
                Assert.That(expandBtn, Is.Not.Null);
                Assert.That((expandBtn?.Content as DevIcon)?.Kind, Is.EqualTo(DevIconKind.Edit));

                Assert.That(box.IsReadOnly, Is.True);
                Assert.That(expandBtn?.IsVisible, Is.True);
                Assert.That(target.MultilineText, Is.EqualTo("Line1\nLine2"));

                // Even if LostFocus fires, raw newlines remain intact.
                box.RaiseEvent(new FocusChangedEventArgs(InputElement.LostFocusEvent));
                Assert.That(target.MultilineText, Is.EqualTo("Line1\nLine2"));
            }
        });
    }

    [Test]
    public void PropertyRowEditorHost_RebuildsEditor_WhenObjectPropertyRuntimeTypeChanges()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var button = new Button { Content = null };
            var (explorer, entry, _) = CreateContext(button, nameof(Button.Content));
            using (explorer)
            {
                var host = new PropertyRowEditorHost
                {
                    Explorer = explorer,
                    Entry = entry,
                };
                var window = new Window { Content = host };
                window.Show();
                try
                {
                    // null object -> PolymorphicTypeSwitcher (DockPanel containing Edit Button)
                    Assert.That(host.Child, Is.InstanceOf<DockPanel>());
                    Assert.That((host.Child as DockPanel)?.Children.OfType<Button>().Any(b => b.Content is DevIcon { Kind: DevIconKind.Edit }), Is.True);

                    // object -> string -> StringAndUri editor (CommitTextBox with InnerRightContent Edit Button)
                    Assert.That(entry.TrySetValue("Hello", out _), Is.True);
                    Assert.That(host.Child, Is.InstanceOf<CommitTextBox>());
                    Assert.That(((host.Child as CommitTextBox)?.InnerRightContent as Button)?.Content, Is.InstanceOf<DevIcon>());

                    // string -> Border -> PolymorphicTypeSwitcher again
                    Assert.That(entry.TrySetValue(new Border(), out _), Is.True);
                    Assert.That(host.Child, Is.InstanceOf<DockPanel>());
                    Assert.That((host.Child as DockPanel)?.Children.OfType<Button>().Any(b => b.Content is DevIcon { Kind: DevIconKind.Edit }), Is.True);

                    // Border -> null
                    Assert.That(entry.TrySetValue(null, out _), Is.True);
                    Assert.That(host.Child, Is.InstanceOf<DockPanel>());
                }
                finally
                {
                    window.Close();
                }
            }
        });
    }

    [Test]
    public void BrushTransformEasingEffect_PreserveCustomSubtypesAndRevertCleanly()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var drawingBrush = new DrawingBrush();
            var transformOps = TransformOperations.Parse("translate(10px, 20px)");
            var customEasing = new QuinticEaseIn();
            var dirShadow = new DropShadowDirectionEffect { Direction = 315, ShadowDepth = 6 };

            var target = new EffectTarget
            {
                Brush = drawingBrush,
                Transform = transformOps,
                Easing = customEasing,
                Effect = dirShadow,
            };

            using var brushExplorer = new PropertiesExplorerViewModel(
                target, "Target", PropertyEditorRegistry.CreateDefault(), NullPropertyMutationRecorder.Instance, [], () => false);
            var entries = brushExplorer.NavigationFrames[0].VisibleEntries;

            PropertyEditorContext Ctx(string name)
            {
                var e = entries.First(x => x.Name == name);
                return new PropertyEditorContext(e, brushExplorer, () => { }, v => (e.TrySetValue(v, out var err), err));
            }

            // Brush: DrawingBrush stays Custom (never Null), reverts back to DrawingBrush.
            var brushVm = new BrushEditorViewModel(Ctx(nameof(EffectTarget.Brush)));
            Assert.That(brushVm.SelectedMode, Is.EqualTo(BrushEditorMode.Custom));
            Assert.That(brushVm.IsCustomMode, Is.True);
            brushVm.SelectedMode = BrushEditorMode.Solid;
            Assert.That(target.Brush, Is.InstanceOf<SolidColorBrush>());
            brushVm.Session.RevertCommand.Execute(null);
            Assert.That(target.Brush, Is.SameAs(drawingBrush));
            Assert.That(brushVm.SelectedMode, Is.EqualTo(BrushEditorMode.Custom));

            // Transform: TransformOperations stays Custom (never None), UniformScale syncs, reverts cleanly.
            var txVm = new TransformEditorViewModel(Ctx(nameof(EffectTarget.Transform)));
            Assert.That(txVm.SelectedMode, Is.EqualTo(TransformEditorMode.Custom));
            txVm.SelectedModeOption = txVm.ModeOptions.First(o => o.Mode == TransformEditorMode.Scale);
            txVm.IsUniformScale = true;
            txVm.ScaleX = 2.0;
            Assert.That(txVm.ScaleY, Is.EqualTo(2.0).Within(0.001));
            txVm.Session.RevertCommand.Execute(null);
            Assert.That(target.Transform, Is.SameAs(transformOps));
            Assert.That(txVm.SelectedMode, Is.EqualTo(TransformEditorMode.Custom));

            // Easing: custom IEasing stays selected as Custom (never (None)), reverts cleanly.
            var easingVm = new EasingEditorViewModel(Ctx(nameof(EffectTarget.Easing)));
            Assert.That(easingVm.IsCustomMode, Is.True);
            easingVm.SelectedPreset = easingVm.Presets.First(p => p.Label == "LinearEasing");
            Assert.That(target.Easing, Is.InstanceOf<LinearEasing>());
            easingVm.Session.RevertCommand.Execute(null);
            Assert.That(target.Easing, Is.SameAs(customEasing));
            Assert.That(easingVm.IsCustomMode, Is.True);

            // Effect: DropShadowDirectionEffect stays Custom (never None), reverts cleanly.
            var effectVm = new EffectEditorViewModel(Ctx(nameof(EffectTarget.Effect)));
            Assert.That(effectVm.SelectedMode, Is.EqualTo(EffectEditorMode.Custom));
            effectVm.SelectedMode = EffectEditorMode.Blur;
            Assert.That(target.Effect, Is.InstanceOf<BlurEffect>());
            effectVm.Session.RevertCommand.Execute(null);
            Assert.That(target.Effect, Is.SameAs(dirShadow));
            Assert.That(effectVm.SelectedMode, Is.EqualTo(EffectEditorMode.Custom));
        });
    }

    [Test]
    public void SegmentedControl_DefaultHugsContent_AndStretchFillsEqually()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var defaultControl = new SegmentedControl
            {
                Items =
                {
                    new SegmentedControlItem { Content = "A", Value = "A" },
                    new SegmentedControlItem { Content = "B", Value = "B" },
                    new SegmentedControlItem { Content = "C", Value = "C" },
                },
            };

            var stretchControl = new SegmentedControl
            {
                Classes = { "stretch" },
                Items =
                {
                    new SegmentedControlItem { Content = "Null", Value = 0 },
                    new SegmentedControlItem { Content = "Solid", Value = 1 },
                    new SegmentedControlItem { Content = "Linear", Value = 2 },
                },
            };

            var panel = new StackPanel
            {
                Width = 300,
                Spacing = 8,
                Children = { defaultControl, stretchControl },
            };

            var app = Application.Current;
            Assert.That(app, Is.Not.Null);
            if (app is null)
            {
                return;
            }

            using var session = new ClassicDiagnostics.Avalonia.Services.DevToolsSession(app, new DevToolsOptions { PersistSettings = false });
            var window = new ClassicDiagnostics.Avalonia.Views.DevToolsWindow(session)
            {
                Width = 320,
                Height = 120,
                Content = panel,
            };
            window.Show();
            try
            {
                panel.Measure(new Size(300, 120));
                panel.Arrange(new Rect(0, 0, 300, 120));

                Assert.That(defaultControl.Bounds.Width, Is.LessThan(200), "Default SegmentedControl should hug content.");
                Assert.That(stretchControl.Bounds.Width, Is.EqualTo(300).Within(1.0), "Stretch SegmentedControl should fill parent width.");
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void CursorAndEnumComboTemplates_HandleNullRecycledItemSafely()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var border = new Border { RenderTransform = new RotateTransform(0) };
            using var explorer = new PropertiesExplorerViewModel(
                border, "Border", PropertyEditorRegistry.CreateDefault(), NullPropertyMutationRecorder.Instance, [], () => false);
            var entries = explorer.NavigationFrames[0].VisibleEntries;

            PropertyEditorContext Ctx(string name)
            {
                var e = entries.First(x => x.Name == name);
                return new PropertyEditorContext(e, explorer, () => { }, v => (e.TrySetValue(v, out var err), err));
            }

            var cursorCombo = (ComboBox)new CursorPropertyEditorProvider().CreateInlineEditor(Ctx(nameof(Border.Cursor)));

            var recycledCursorBorder = cursorCombo.ItemTemplate?.Build(null) as Border;
            var recycledCursorText = (recycledCursorBorder?.Child as DockPanel)?.Children.OfType<TextBlock>().SingleOrDefault();
            Assert.That(recycledCursorText?.Text, Is.EqualTo(string.Empty));
            Assert.That(recycledCursorBorder?.Cursor, Is.Null);

            var defaultRow = cursorCombo.ItemTemplate?.Build(cursorCombo.ItemsSource?.Cast<object>().First()) as Border;
            var defaultTexts = (defaultRow?.Child as DockPanel)?.Children.OfType<TextBlock>().Select(t => t.Text).ToList();
            Assert.That(defaultTexts, Does.Contain("(default)"));

            var handRow = cursorCombo.ItemTemplate?.Build(StandardCursorType.Hand) as Border;
            Assert.That(handRow?.Cursor, Is.Null, "Cursor preview should apply only to the preview badge, not the entire row.");
            var handBadge = (handRow?.Child as DockPanel)?.Children.OfType<Border>().SingleOrDefault();
            Assert.That(handBadge?.Cursor?.ToString(), Is.EqualTo(nameof(StandardCursorType.Hand)));
            Assert.That((handBadge?.Child as DevIcon)?.Kind, Is.EqualTo(DevIconKind.Eye));

            var noneRow = cursorCombo.ItemTemplate?.Build(StandardCursorType.None) as Border;
            var noneTexts = (noneRow?.Child as DockPanel)?.Children.OfType<TextBlock>().Select(t => t.Text).ToList();
            Assert.That(noneTexts, Does.Contain("(hidden)"));

            var enumCombo = (ComboBox)new EnumPropertyEditorProvider().CreateInlineEditor(Ctx(nameof(Border.HorizontalAlignment)));
            var recycledEnum = enumCombo.ItemTemplate?.Build(null) as TextBlock;
            Assert.That(recycledEnum?.Text, Is.EqualTo(string.Empty));

            // Unified null/none labels across reference types vs BoxShadows struct.
            Assert.That(TransformEditorViewModel.FormatTransformSummary(null), Is.EqualTo("(null)"));
            Assert.That(EffectEditorViewModel.FormatSummary(null), Is.EqualTo("(null)"));
            Assert.That(GeometryEditorViewModel.FormatSummary(null), Is.EqualTo("(null)"));
            Assert.That(BoxShadowsEditorViewModel.FormatSummary(default(BoxShadows)), Is.EqualTo("(none)"));

            var txVm = new TransformEditorViewModel(Ctx(nameof(Border.RenderTransform)));
            foreach (var preset in new[] { "-180", "-90", "-45", "0", "45", "90", "180" })
            {
                txVm.SetAnglePresetCommand.Execute(preset);
                Assert.That(txVm.Angle, Is.EqualTo(double.Parse(preset, System.Globalization.CultureInfo.InvariantCulture)).Within(0.001));
            }
        });
    }

    [Test]
    public void PropertiesTableEnhancements_ColumnWidthGroupsLocalValueAndRowPanel()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var border = new Border();
            using var explorer = new PropertiesExplorerViewModel(
                border, "Border", PropertyEditorRegistry.CreateDefault(), NullPropertyMutationRecorder.Instance, [], () => false);
            var pane = explorer.NavigationFrames[0];

            // Column width clamps cleanly between 90 and 360.
            var notified = 0;
            pane.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(PropertyPaneViewModel.NameColumnWidth))
                {
                    notified++;
                }
            };
            explorer.NameColumnWidth = 20;
            Assert.That(explorer.NameColumnWidth, Is.EqualTo(PropertiesExplorerViewModel.MinNameColumnWidth));
            explorer.NameColumnWidth = 900;
            Assert.That(explorer.NameColumnWidth, Is.EqualTo(PropertiesExplorerViewModel.MaxNameColumnWidth));
            Assert.That(notified, Is.EqualTo(2));

            // Group index returns ordered groups covering all visible entries.
            var groups = pane.GetVisibleGroups();
            Assert.That(groups.Count, Is.GreaterThan(0));
            Assert.That(groups.Sum(g => g.Count), Is.EqualTo(pane.VisibleEntries.Count));

            // IsLocalValue toggles accurately with TrySetValue / ClearValue.
            var opacityEntry = pane.VisibleEntries.First(e => e.Name == nameof(Border.Opacity));
            Assert.That(opacityEntry.IsLocalValue, Is.False);
            Assert.That(opacityEntry.TrySetValue(0.5, out _), Is.True);
            Assert.That(opacityEntry.IsLocalValue, Is.True);
            opacityEntry.ClearValue();
            Assert.That(opacityEntry.IsLocalValue, Is.False);

            // PropertyValueRowPanel caps Value width and left-aligns Actions right after it.
            var valueControl = new Border { Height = 22 };
            var actionsControl = new StackPanel { Width = 60, Height = 22, HorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment.Left };
            var rowPanel = new PropertyValueRowPanel
            {
                MaxValueWidth = 340,
                MinActionsWidth = 64,
                ColumnSpacing = 6,
                Children = { valueControl, actionsControl },
            };
            rowPanel.Measure(new Size(600, 24));
            rowPanel.Arrange(new Rect(0, 0, 600, 24));
            Assert.That(valueControl.Bounds.Width, Is.EqualTo(340).Within(0.5));
            Assert.That(actionsControl.Bounds.Left, Is.EqualTo(346).Within(0.5));
        });
    }

    [Test]
    public void StickyGroupHeader_MatchesInlineHeightBorderAndTopAlignedJumpScroll()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var app = Application.Current;
            Assert.That(app, Is.Not.Null);
            if (app is null)
            {
                return;
            }

            using var session = new ClassicDiagnostics.Avalonia.Services.DevToolsSession(app, new DevToolsOptions { PersistSettings = false });
            var button = new Button { Content = "Target" };
            var hostWindow = new Window { Width = 300, Height = 200, Content = button };
            hostWindow.Show();

            var devWindow = new ClassicDiagnostics.Avalonia.Views.DevToolsWindow(session)
            {
                Width = 1080,
                Height = 680,
            };
            devWindow.Show();
            try
            {
                global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                session.RootRegistry.RefreshHostTopLevels();

                var elementsVm = devWindow.ViewModel.Elements;
                elementsVm.SelectTarget(button);
                elementsVm.SelectedDetailsTab = ClassicDiagnostics.Avalonia.Views.Elements.ElementsDetailsTab.Properties;
                devWindow.UpdateLayout();
                global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                var paneView = global::Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(devWindow)
                    .OfType<PropertyPaneView>()
                    .First();
                var paneVm = paneView.ViewModel;
                Assert.That(paneVm, Is.Not.Null);
                if (paneVm is null)
                {
                    return;
                }

                // Ensure all groups are included so jumping downward has plenty of scrollable height.
                var groups = paneVm.GetVisibleGroups();
                Assert.That(groups.Count, Is.GreaterThan(1));
                Assert.That(paneVm.VisibleEntries[0].IsFirstVisibleGroup, Is.True);
                for (var i = 1; i < groups.Count; i++)
                {
                    Assert.That(groups[i].FirstEntry.IsFirstVisibleGroup, Is.False);
                }

                var inlineFirstHeader = global::Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(paneView)
                    .OfType<Border>()
                    .First(b => b.Classes.Contains("dev-prop-group") && !b.Classes.Contains("dev-prop-sticky") && b.IsVisible);
                var stickyHeader = paneView.FindControl<Border>("StickyGroupHeader");
                var stickyText = paneView.FindControl<TextBlock>("StickyGroupHeaderText");
                var listBox = paneView.FindControl<ListBox>("PropertyList");
                Assert.That(stickyHeader, Is.Not.Null);
                Assert.That(stickyText, Is.Not.Null);
                Assert.That(listBox, Is.Not.Null);

                Assert.That(inlineFirstHeader.BorderThickness, Is.EqualTo(new Thickness(0, 0, 0, 1)));
                Assert.That(stickyHeader?.BorderThickness, Is.EqualTo(new Thickness(0, 0, 0, 1)));

                // Focus row 0 beforehand so we also verify closing a jump menu never yanks scroll back to row 0.
                listBox?.ContainerFromIndex(0)?.Focus();

                // Jump downward to the second group (e.g., CLR Properties).
                var targetGroup = groups[1];
                paneView.ScrollToGroup(targetGroup.FirstEntry);
                devWindow.UpdateLayout();
                global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                devWindow.UpdateLayout();
                global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                Assert.That(stickyHeader?.IsVisible, Is.True);
                Assert.That(stickyHeader?.Bounds.Height, Is.EqualTo(inlineFirstHeader.Bounds.Height).Within(0.5));
                Assert.That(stickyText?.Text, Is.EqualTo(targetGroup.Title));

                var sv = listBox is not null
                    ? global::Avalonia.VisualTree.VisualExtensions.FindDescendantOfType<ScrollViewer>(listBox)
                    : null;
                Assert.That(sv, Is.Not.Null);
                Assert.That(sv?.BringIntoViewOnFocusChange, Is.False);
                var jumpedOffsetY = sv?.Offset.Y ?? 0.0;
                Assert.That(jumpedOffsetY, Is.GreaterThan(0.5));

                var targetContainer = listBox?.ContainerFromItem(targetGroup.FirstEntry) as ListBoxItem;
                Assert.That(targetContainer, Is.Not.Null);
                var pt = sv is not null ? targetContainer?.TranslatePoint(default, sv) : null;
                var atBottom = sv is not null && sv.Offset.Y >= Math.Max(0, sv.Extent.Height - sv.Viewport.Height) - 1.0;
                Assert.That(pt.HasValue && (Math.Abs(pt.Value.Y) <= 1.0 || atBottom), Is.True, $"Expected target group at top (or bottom extent), got Y={pt?.Y}");

                // Simulating focus restoration to an earlier row must not yank ScrollViewer back to top.
                listBox?.ContainerFromIndex(0)?.Focus();
                devWindow.UpdateLayout();
                global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.That(sv?.Offset.Y ?? 0.0, Is.EqualTo(jumpedOffsetY).Within(0.5));
            }
            finally
            {
                devWindow.Close();
                hostWindow.Close();
            }
        });
    }
}
