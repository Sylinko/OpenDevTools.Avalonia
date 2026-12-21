using System.Collections.ObjectModel;
using System.ComponentModel;
using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Inspection.Properties;
using OpenDevTools.Avalonia.Views.Elements.Properties;
using OpenDevTools.Avalonia.Views.Elements.Properties.Editors;
using OpenDevTools.Avalonia.Views.Elements.Properties.Editors.Flyouts;

namespace OpenDevTools.Avalonia.Tests.Inspection;

[TestFixture]
public class EditorReversibilityTests
{
    [Test]
    public void CommitTextBox_ControlledHandlerClampedToSameValue_SnapsTextBack()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var box = new CommitTextBox { CommittedText = "255" };
            var commitCount = 0;
            box.CommitRequested += (_, args) =>
            {
                commitCount++;
                var parsed = int.Parse(args.Text ?? "0");
                var clamped = Math.Clamp(parsed, 0, 255).ToString();
                box.CommittedText = clamped;
            };

            box.Text = "999";
            box.RaiseEvent(new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = Key.Enter,
            });

            Assert.Multiple(() =>
            {
                Assert.That(commitCount, Is.EqualTo(1));
                Assert.That(box.CommittedText, Is.EqualTo("255"));
                Assert.That(box.Text, Is.EqualTo("255"));
            });
        });
    }

    [Test]
    public void ThicknessEditor_RejectsNonFinite_AndClearsValidationErrorsOnValidCommit()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var app = Application.Current;
            Assert.That(app, Is.Not.Null);
            if (app is null)
            {
                return;
            }

            var originalClock = OpenDevTools.Avalonia.Internals.AvaloniaInternals.GetGlobalClock();
            try
            {
                using var session = new OpenDevTools.Avalonia.Services.DevToolsSession(app, new DevToolsOptions { PersistSettings = false });
                var editor = new ThicknessEditor { Thickness = new Thickness(1, 2, 3, 4) };
                var host = new OpenDevTools.Avalonia.Views.DevToolsWindow(session)
                {
                    Width = 300,
                    Height = 200,
                    Content = editor,
                };
                host.Show();
                host.UpdateLayout();
                try
                {
                    var leftBox = editor.GetVisualDescendants().OfType<CommitTextBox>().FirstOrDefault(b => b.Name == "PART_Left");
                    Assert.That(leftBox, Is.Not.Null);
                    if (leftBox is null)
                    {
                        return;
                    }

                    leftBox.Text = "NaN";
                    leftBox.RaiseEvent(new KeyEventArgs
                    {
                        RoutedEvent = InputElement.KeyDownEvent,
                        Key = Key.Enter,
                    });
                    Assert.Multiple(() =>
                    {
                        Assert.That(DataValidationErrors.GetHasErrors(leftBox), Is.True);
                        Assert.That(editor.Thickness.Left, Is.EqualTo(1));
                        Assert.That(leftBox.Text, Is.EqualTo("1"));
                    });

                    leftBox.Text = "12.5";
                    leftBox.RaiseEvent(new KeyEventArgs
                    {
                        RoutedEvent = InputElement.KeyDownEvent,
                        Key = Key.Enter,
                    });
                    Assert.Multiple(() =>
                    {
                        Assert.That(DataValidationErrors.GetHasErrors(leftBox), Is.False);
                        Assert.That(editor.Thickness.Left, Is.EqualTo(12.5));
                        Assert.That(leftBox.CommittedText, Is.EqualTo("12.5"));
                    });
                }
                finally
                {
                    host.Close();
                }
            }
            finally
            {
                if (originalClock is not null)
                {
                    OpenDevTools.Avalonia.Internals.AvaloniaInternals.SetGlobalClock(originalClock);
                }
            }
        });
    }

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

            using var session = new OpenDevTools.Avalonia.Services.DevToolsSession(app, new DevToolsOptions { PersistSettings = false });
            var window = new OpenDevTools.Avalonia.Views.DevToolsWindow(session)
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

            using var session = new OpenDevTools.Avalonia.Services.DevToolsSession(app, new DevToolsOptions { PersistSettings = false });
            var button = new Button { Content = "Target" };
            var hostWindow = new Window { Width = 300, Height = 200, Content = button };
            hostWindow.Show();

            var devWindow = new OpenDevTools.Avalonia.Views.DevToolsWindow(session)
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
                elementsVm.SelectedDetailsTab = OpenDevTools.Avalonia.Views.Elements.ElementsDetailsTab.Properties;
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

    [Test]
    public void BrushTransformEasingEditors_PreserveStateAndRevertCleanly()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var target = new EditorTarget();
            var originalGroup = target.Group;
            var originalGroupCount = originalGroup.Children.Count;
            var originalSpline = target.Spline;
            var originalX1 = originalSpline.X1;

            var registry = PropertyEditorRegistry.CreateDefault();
            using var explorer = new PropertiesExplorerViewModel(
                target,
                "EditorTarget",
                registry,
                NullPropertyMutationRecorder.Instance,
                [],
                () => false);
            var pane = explorer.NavigationFrames[0];

            // Brush invalid point/scalar parse leaves previous values intact.
            var brushEntry = pane.VisibleEntries.First(e => e.Name == nameof(EditorTarget.Brush));
            var brushVm = new BrushEditorViewModel(CreateContext(brushEntry, explorer));
            var expectedStart = brushVm.StartPointText;
            Assert.That(brushVm.ApplyStartPoint("not-a-point"), Is.False);
            Assert.That(brushVm.StartPointText, Is.EqualTo(expectedStart));

            var radialEntry = pane.VisibleEntries.First(e => e.Name == nameof(EditorTarget.RadialBrush));
            var radialVm = new BrushEditorViewModel(CreateContext(radialEntry, explorer));
            var expectedRadius = radialVm.RadiusXText;
            Assert.That(radialVm.ApplyRadiusX("bad"), Is.False);
            Assert.That(radialVm.RadiusXText, Is.EqualTo(expectedRadius));

            // TransformGroup add + Revert keeps original instance untouched.
            var groupEntry = pane.VisibleEntries.First(e => e.Name == nameof(EditorTarget.Group));
            var transformVm = new TransformEditorViewModel(CreateContext(groupEntry, explorer));
            transformVm.AddGroupChildCommand.Execute("Translate");
            Assert.That(target.Group.Children, Has.Count.EqualTo(originalGroupCount + 1));
            Assert.That(originalGroup.Children, Has.Count.EqualTo(originalGroupCount));
            transformVm.Session.Revert();
            Assert.That(target.Group, Is.SameAs(originalGroup));
            Assert.That(target.Group.Children, Has.Count.EqualTo(originalGroupCount));

            // SplineEasing edit + Revert keeps original instance untouched.
            var splineEntry = pane.VisibleEntries.First(e => e.Name == nameof(EditorTarget.Spline));
            var easingVm = new EasingEditorViewModel(CreateContext(splineEntry, explorer));
            easingVm.X1 = 0.85;
            Assert.That(target.Spline.X1, Is.EqualTo(0.85).Within(0.0001));
            Assert.That(originalSpline.X1, Is.EqualTo(originalX1).Within(0.0001));
            easingVm.Session.Revert();
            Assert.That(target.Spline, Is.SameAs(originalSpline));
            Assert.That(target.Spline.X1, Is.EqualTo(originalX1).Within(0.0001));
        });
    }

    [Test]
    public void FlyoutEditors_OpeningWithoutUserInteraction_DoesNotRecordSpuriousChanges()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var target = new FlyoutMountTarget();
            var recorder = new InMemoryPropertyMutationRecorder();
            var registry = PropertyEditorRegistry.CreateDefault();
            using var explorer = new PropertiesExplorerViewModel(
                target,
                "FlyoutMountTarget",
                registry,
                recorder,
                [],
                () => false);
            var pane = explorer.NavigationFrames[0];

            var propertyNames = new[]
            {
                nameof(FlyoutMountTarget.SolidBrush),
                nameof(FlyoutMountTarget.LinearBrush),
                nameof(FlyoutMountTarget.RadialBrush),
                nameof(FlyoutMountTarget.ConicBrush),
                nameof(FlyoutMountTarget.NullBrush),
                nameof(FlyoutMountTarget.Rotate),
                nameof(FlyoutMountTarget.Group),
                nameof(FlyoutMountTarget.Blur),
                nameof(FlyoutMountTarget.Spline),
            };

            foreach (var name in propertyNames)
            {
                var entry = pane.VisibleEntries.First(e => e.Name == name);
                var provider = registry.Resolve(entry);
                var flyoutControl = provider.CreateFlyoutEditor(CreateContext(entry, explorer));
                Assert.That(flyoutControl, Is.Not.Null, $"Flyout editor null for {name}");

                var host = new Window
                {
                    Width = 400,
                    Height = 600,
                    Content = flyoutControl,
                };
                try
                {
                    host.Show();
                    Dispatcher.UIThread.RunJobs();
                    host.UpdateLayout();
                    Dispatcher.UIThread.RunJobs();
                }
                finally
                {
                    host.Close();
                }

                Assert.That(
                    recorder.Records,
                    Is.Empty,
                    $"Opening flyout for {name} recorded unexpected mutations: " +
                    string.Join(", ", recorder.Records.Select(r => $"{r.PropertyName}: {r.OldValue} -> {r.NewValue}")));
            }
        });
    }

    private static PropertyEditorContext CreateContext(PropertyEntry entry, PropertiesExplorerViewModel explorer)
    {
        return new PropertyEditorContext(
            entry,
            explorer,
            () => { },
            v => (entry.TrySetValue(v, out var err), err));
    }

    private sealed class EditorTarget
    {
        public IBrush Brush { get; set; } = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0.2, 0.3, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0.8, 0.9, RelativeUnit.Relative),
            GradientStops = { new GradientStop(Colors.Blue, 0), new GradientStop(Colors.Purple, 1) },
        };

        public IBrush RadialBrush { get; set; } = new RadialGradientBrush
        {
            RadiusX = new RelativeScalar(0.35, RelativeUnit.Relative),
            RadiusY = new RelativeScalar(0.45, RelativeUnit.Relative),
            GradientStops = { new GradientStop(Colors.Cyan, 0), new GradientStop(Colors.Navy, 1) },
        };

        public TransformGroup Group { get; set; } = new()
        {
            Children = { new RotateTransform(15) },
        };

        public SplineEasing Spline { get; set; } = new()
        {
            X1 = 0.2,
            Y1 = 0.1,
            X2 = 0.7,
            Y2 = 0.9,
        };
    }

    private sealed class FlyoutMountTarget
    {
        public IBrush? SolidBrush { get; set; } = new SolidColorBrush(Colors.SteelBlue);

        public IBrush? LinearBrush { get; set; } = new LinearGradientBrush
        {
            GradientStops = { new GradientStop(Colors.Blue, 0), new GradientStop(Colors.Purple, 1) },
        };

        public IBrush? RadialBrush { get; set; } = new RadialGradientBrush
        {
            GradientStops = { new GradientStop(Colors.Cyan, 0), new GradientStop(Colors.Navy, 1) },
        };

        public IBrush? ConicBrush { get; set; } = new ConicGradientBrush
        {
            GradientStops = { new GradientStop(Colors.Orange, 0), new GradientStop(Colors.Red, 1) },
        };

        public IBrush? NullBrush { get; set; }

        public ITransform? Rotate { get; set; } = new RotateTransform(30);

        public ITransform? Group { get; set; } = new TransformGroup
        {
            Children = { new RotateTransform(15), new TranslateTransform(4, 8) },
        };

        public IEffect? Blur { get; set; } = new BlurEffect { Radius = 6 };

        public IEasing? Spline { get; set; } = new SplineEasing
        {
            X1 = 0.2,
            Y1 = 0.1,
            X2 = 0.7,
            Y2 = 0.9,
        };
    }

    private sealed class DynamicValueTarget : INotifyPropertyChanged
    {
        private int _count = 10;
        private string? _label = "Hello";
        private object? _value = "hello";
        private HorizontalAlignment _alignment = HorizontalAlignment.Left;

        public int Count
        {
            get => _count;
            set
            {
                _count = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Count)));
            }
        }

        public string? Label
        {
            get => _label;
            set
            {
                _label = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Label)));
            }
        }

        public object? Value
        {
            get => _value;
            set
            {
                _value = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Value)));
            }
        }

        public HorizontalAlignment Alignment
        {
            get => _alignment;
            set
            {
                _alignment = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Alignment)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    private static (PropertiesExplorerViewModel Explorer, PropertyPaneViewModel Pane, PropertyEntry Entry) CreatePaneContext(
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
        var pane = explorer.NavigationFrames[0];
        var entry = pane.VisibleEntries.First(e => e.Name == propertyName);
        return (explorer, pane, entry);
    }

    [Test]
    public void PropertyPane_ExternalUpdateWhileEditingText_PreservesUserDraft_AndCommitsOnBlur()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var target = new DynamicValueTarget { Count = 10 };
            var (explorer, pane, entry) = CreatePaneContext(target, nameof(DynamicValueTarget.Count));
            using var _ = explorer;

            var rowHost = new PropertyRowEditorHost
            {
                Explorer = explorer,
                Pane = pane,
                Entry = entry,
            };
            var other = new TextBox();
            var host = new Window
            {
                Width = 300,
                Height = 120,
                Content = new StackPanel { Children = { rowHost, other } },
            };
            host.Show();
            try
            {
                host.UpdateLayout();
                var box = (CommitTextBox?)rowHost.Child;
                Assert.That(box, Is.Not.Null);
                if (box is null)
                {
                    return;
                }

                box.Focus();
                Dispatcher.UIThread.RunJobs();
                Assert.That(box.IsFocused, Is.True);

                box.Text = "99";
                target.Count = 20;
                pane.ProcessPendingRefreshes();
                Assert.That(box.Text, Is.EqualTo("99"));

                other.Focus();
                Dispatcher.UIThread.RunJobs();
                Assert.Multiple(() =>
                {
                    Assert.That(target.Count, Is.EqualTo(99));
                    Assert.That(box.CommittedText, Is.EqualTo("99"));
                    Assert.That(box.Text, Is.EqualTo("99"));
                });
            }
            finally
            {
                host.Close();
            }
        });
    }

    [Test]
    public void PropertyPane_ExternalUpdateWhileFocusedWithoutEdit_SyncsOnBlurWithoutOverwritingExternalValue()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var target = new DynamicValueTarget { Count = 10 };
            var (explorer, pane, entry) = CreatePaneContext(target, nameof(DynamicValueTarget.Count));
            using var _ = explorer;

            var rowHost = new PropertyRowEditorHost
            {
                Explorer = explorer,
                Pane = pane,
                Entry = entry,
            };
            var other = new TextBox();
            var host = new Window
            {
                Width = 300,
                Height = 120,
                Content = new StackPanel { Children = { rowHost, other } },
            };
            host.Show();
            try
            {
                host.UpdateLayout();
                var box = (CommitTextBox?)rowHost.Child;
                Assert.That(box, Is.Not.Null);
                if (box is null)
                {
                    return;
                }

                box.Focus();
                Dispatcher.UIThread.RunJobs();
                Assert.That(box.IsFocused, Is.True);

                target.Count = 25;
                pane.ProcessPendingRefreshes();
                Assert.That(box.Text, Is.EqualTo("10"));

                other.Focus();
                Dispatcher.UIThread.RunJobs();
                Assert.Multiple(() =>
                {
                    Assert.That(target.Count, Is.EqualTo(25));
                    Assert.That(box.Text, Is.EqualTo("25"));
                });
            }
            finally
            {
                host.Close();
            }
        });
    }

    [Test]
    public void PropertyPane_EditRevertedBackToOriginalWhileExternalChanged_SyncsOnBlurWithoutOverwriting()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var target = new DynamicValueTarget { Count = 10 };
            var (explorer, pane, entry) = CreatePaneContext(target, nameof(DynamicValueTarget.Count));
            using var _ = explorer;

            var rowHost = new PropertyRowEditorHost
            {
                Explorer = explorer,
                Pane = pane,
                Entry = entry,
            };
            var other = new TextBox();
            var host = new Window
            {
                Width = 300,
                Height = 120,
                Content = new StackPanel { Children = { rowHost, other } },
            };
            host.Show();
            try
            {
                host.UpdateLayout();
                var box = (CommitTextBox?)rowHost.Child;
                Assert.That(box, Is.Not.Null);
                if (box is null)
                {
                    return;
                }

                box.Focus();
                Dispatcher.UIThread.RunJobs();
                Assert.That(box.IsFocused, Is.True);

                box.Text = "99";
                box.Text = "10";
                target.Count = 25;
                pane.ProcessPendingRefreshes();
                Assert.That(box.Text, Is.EqualTo("10"));

                other.Focus();
                Dispatcher.UIThread.RunJobs();
                Assert.Multiple(() =>
                {
                    Assert.That(target.Count, Is.EqualTo(25));
                    Assert.That(box.Text, Is.EqualTo("25"));
                });
            }
            finally
            {
                host.Close();
            }
        });
    }

    [Test]
    public void PropertyPane_StringBecomesMultilineWhileFocused_AppliesReadOnlyAtomicallyOnBlur()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var target = new DynamicValueTarget { Label = "Single" };
            var (explorer, pane, entry) = CreatePaneContext(target, nameof(DynamicValueTarget.Label));
            using var _ = explorer;

            var rowHost = new PropertyRowEditorHost
            {
                Explorer = explorer,
                Pane = pane,
                Entry = entry,
            };
            var other = new TextBox();
            var host = new Window
            {
                Width = 300,
                Height = 120,
                Content = new StackPanel { Children = { rowHost, other } },
            };
            host.Show();
            try
            {
                host.UpdateLayout();
                var box = (CommitTextBox?)rowHost.Child;
                Assert.That(box, Is.Not.Null);
                if (box is null)
                {
                    return;
                }

                box.Focus();
                Dispatcher.UIThread.RunJobs();
                Assert.That(box.IsReadOnly, Is.False);

                target.Label = "Line1\nLine2";
                pane.ProcessPendingRefreshes();
                Assert.Multiple(() =>
                {
                    Assert.That(box.IsReadOnly, Is.False);
                    Assert.That(box.Text, Is.EqualTo("Single"));
                });

                other.Focus();
                Dispatcher.UIThread.RunJobs();
                Assert.Multiple(() =>
                {
                    Assert.That(box.IsReadOnly, Is.True);
                    Assert.That(box.Text, Is.EqualTo("Line1 ↵ Line2"));
                });
            }
            finally
            {
                host.Close();
            }
        });
    }

    [Test]
    public void PropertyRowEditorHost_RuntimeTypeChangeWhileFocused_DefersRebuildUntilBlur()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var target = new DynamicValueTarget { Value = "hello" };
            var (explorer, pane, entry) = CreatePaneContext(target, nameof(DynamicValueTarget.Value));
            using var _ = explorer;

            var rowHost = new PropertyRowEditorHost
            {
                Explorer = explorer,
                Pane = pane,
                Entry = entry,
            };
            var other = new TextBox();
            var host = new Window
            {
                Width = 300,
                Height = 120,
                Content = new StackPanel { Children = { rowHost, other } },
            };
            host.Show();
            try
            {
                host.UpdateLayout();
                var initialEditor = rowHost.Child as CommitTextBox;
                Assert.That(initialEditor, Is.Not.Null);

                initialEditor?.Focus();
                Dispatcher.UIThread.RunJobs();
                Assert.That(rowHost.IsKeyboardFocusWithin, Is.True);

                target.Value = 42;
                pane.ProcessPendingRefreshes();
                Dispatcher.UIThread.RunJobs();
                Assert.That(rowHost.Child, Is.SameAs(initialEditor));

                other.Focus();
                Dispatcher.UIThread.RunJobs();
                Assert.That(rowHost.Child, Is.InstanceOf<DockPanel>());
            }
            finally
            {
                host.Close();
            }
        });
    }

    [Test]
    public void PropertyPane_EnumComboBoxDropDownOpen_DefersSyncUntilClosed()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var target = new DynamicValueTarget { Alignment = HorizontalAlignment.Left };
            var (explorer, pane, entry) = CreatePaneContext(target, nameof(DynamicValueTarget.Alignment));
            using var _ = explorer;

            var rowHost = new PropertyRowEditorHost
            {
                Explorer = explorer,
                Pane = pane,
                Entry = entry,
            };
            var host = new Window
            {
                Width = 300,
                Height = 200,
                Content = rowHost,
            };
            host.Show();
            try
            {
                host.UpdateLayout();
                var combo = rowHost.Child as ComboBox;
                Assert.That(combo, Is.Not.Null);
                if (combo is null)
                {
                    return;
                }

                Assert.That(combo.SelectedItem, Is.EqualTo(HorizontalAlignment.Left));

                combo.IsDropDownOpen = true;
                Dispatcher.UIThread.RunJobs();

                target.Alignment = HorizontalAlignment.Right;
                pane.ProcessPendingRefreshes();
                Assert.That(combo.SelectedItem, Is.EqualTo(HorizontalAlignment.Left));

                combo.IsDropDownOpen = false;
                Dispatcher.UIThread.RunJobs();
                Assert.That(combo.SelectedItem, Is.EqualTo(HorizontalAlignment.Right));
            }
            finally
            {
                host.Close();
            }
        });
    }

    [Test]
    public void PropertyPane_ColumnsModeFocusTransfer_ReleasesPreviousPaneEditingLock()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var targetA = new DynamicValueTarget { Count = 10 };
            var targetB = new DynamicValueTarget { Count = 50 };
            var (explorerA, paneA, entryA) = CreatePaneContext(targetA, nameof(DynamicValueTarget.Count));
            var (explorerB, paneB, entryB) = CreatePaneContext(targetB, nameof(DynamicValueTarget.Count));
            using var _a = explorerA;
            using var _b = explorerB;

            var hostA = new PropertyRowEditorHost { Explorer = explorerA, Pane = paneA, Entry = entryA };
            var hostB = new PropertyRowEditorHost { Explorer = explorerB, Pane = paneB, Entry = entryB };
            var window = new Window
            {
                Width = 400,
                Height = 140,
                Content = new StackPanel { Children = { hostA, hostB } },
            };
            window.Show();
            try
            {
                window.UpdateLayout();
                var boxA = (CommitTextBox?)hostA.Child;
                var boxB = (CommitTextBox?)hostB.Child;
                Assert.That(boxA, Is.Not.Null);
                Assert.That(boxB, Is.Not.Null);
                if (boxA is null || boxB is null)
                {
                    return;
                }

                boxA.Focus();
                Dispatcher.UIThread.RunJobs();
                targetA.Count = 30;
                paneA.ProcessPendingRefreshes();
                Assert.That(boxA.Text, Is.EqualTo("10"));

                // Jumping directly to Pane B's editor must immediately release Pane A's edit lock.
                boxB.Focus();
                Dispatcher.UIThread.RunJobs();
                Assert.Multiple(() =>
                {
                    Assert.That(targetA.Count, Is.EqualTo(30));
                    Assert.That(boxA.Text, Is.EqualTo("30"));
                });
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void PropertyPaneViewModel_InlineEditingActive_DefersCollectionAndUnsetRebuildsUntilFinished()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var items = new ObservableCollection<string> { "Alpha" };
            using var explorer = new PropertiesExplorerViewModel(
                items,
                "Items",
                PropertyEditorRegistry.CreateDefault(),
                NullPropertyMutationRecorder.Instance,
                [],
                () => false);
            var pane = explorer.NavigationFrames[0];
            var editingEntry = pane.VisibleEntries.First(e => e.Kind == PropertyEntryKind.CollectionItem);
            Assert.That(pane.VisibleEntries.Count(e => e.Kind == PropertyEntryKind.CollectionItem), Is.EqualTo(1));

            pane.BeginEditing(editingEntry);
            items.Add("Beta");
            pane.ProcessPendingRefreshes();
            Assert.That(pane.VisibleEntries.Count(e => e.Kind == PropertyEntryKind.CollectionItem), Is.EqualTo(1));

            pane.EndEditing(editingEntry);
            Assert.That(pane.VisibleEntries.Count(e => e.Kind == PropertyEntryKind.CollectionItem), Is.EqualTo(2));

            // Verify unset-visibility toggle rebuild is also deferred while an entry is being edited.
            var border = new Border();
            using var borderExplorer = new PropertiesExplorerViewModel(
                border,
                "Border",
                PropertyEditorRegistry.CreateDefault(),
                NullPropertyMutationRecorder.Instance,
                [],
                () => false);
            var borderPane = borderExplorer.NavigationFrames[0];
            borderPane.ShowUnsetProperties = false;
            Assert.That(borderPane.VisibleEntries.Any(e => e.Name == nameof(Border.Width)), Is.False);
            var borderEditingEntry = borderPane.VisibleEntries.First();

            borderPane.BeginEditing(borderEditingEntry);
            border.Width = 123;
            borderPane.ProcessPendingRefreshes();
            Assert.That(borderPane.VisibleEntries.Any(e => e.Name == nameof(Border.Width)), Is.False);

            borderPane.EndEditing(borderEditingEntry);
            Assert.That(borderPane.VisibleEntries.Any(e => e.Name == nameof(Border.Width)), Is.True);
        });
    }

    [Test]
    public void ElementLayoutViewModel_ExternalThicknessChangeWhileEditing_DefersThicknessSyncUntilBlur()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var border = new Border { Margin = new Thickness(4), Width = 100, Height = 50 };
            using var vm = new OpenDevTools.Avalonia.Inspection.Styles.ElementLayoutViewModel(border);
            Assert.That(vm.MarginThickness, Is.EqualTo(new Thickness(4)));

            vm.SetEditing(true);
            border.Margin = new Thickness(16);
            border.Width = 200;
            Assert.Multiple(() =>
            {
                Assert.That(vm.MarginThickness, Is.EqualTo(new Thickness(4)));
                Assert.That(vm.WidthConstraint, Does.Contain("200"));
            });

            vm.SetEditing(false);
            Assert.That(vm.MarginThickness, Is.EqualTo(new Thickness(16)));
        });
    }
}
