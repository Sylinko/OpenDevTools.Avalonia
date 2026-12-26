using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Controls.DetachableInspector;
using OpenDevTools.Avalonia.Inspection.Properties;
using OpenDevTools.Avalonia.Internals;
using OpenDevTools.Avalonia.Services;
using OpenDevTools.Avalonia.Views;
using OpenDevTools.Avalonia.Views.Elements.Properties;
using OpenDevTools.Avalonia.Views.Elements.Properties.Editors.Flyouts;
using OpenDevTools.Avalonia.Views.Elements.Properties.Editors;

namespace OpenDevTools.Avalonia.Tests.Controls;

[TestFixture]
public class DetachableInspectorTests
{
    private sealed class EditorTarget : StyledElement
    {
        public IBrush? Brush { get; set; }

        public BoxShadows Shadows { get; set; }

        public IEffect? Effect { get; set; }
    }

    [TestCase(1.0)]
    [TestCase(1.25)]
    [TestCase(1.5)]
    [TestCase(2.0)]
    public void CalculateInitialBounds_AlignsVisibleCardAndScalesWithDesktopScaling(double scaling)
    {
        var anchorTopLeft = new PixelPoint(400, 200);
        var anchorSize = new Size(40, 24);
        var margin = DetachableInspectorWindow.ShadowMargin;
        const double contentW = 300;
        const double estBodyH = 200;

        var (rightPos, widthDip) = DetachableInspectorWindow.CalculateInitialBounds(
            anchorTopLeft,
            anchorSize,
            PlacementMode.BottomEdgeAlignedRight,
            contentW,
            estBodyH,
            scaling,
            workingAreaPx: null);

        var expectedRightCardX = 400 + (int)Math.Round(40 * scaling) - (int)Math.Round(contentW * scaling);
        var expectedBottomCardY = 200 + (int)Math.Round(24 * scaling) + (int)Math.Round(4 * scaling);
        Assert.That(widthDip, Is.EqualTo(contentW + margin.Left + margin.Right).Within(0.01));
        Assert.That(rightPos.X, Is.EqualTo(expectedRightCardX - (int)Math.Round(margin.Left * scaling)));
        Assert.That(rightPos.Y, Is.EqualTo(expectedBottomCardY - (int)Math.Round(margin.Top * scaling)));

        var (leftPos, _) = DetachableInspectorWindow.CalculateInitialBounds(
            anchorTopLeft,
            anchorSize,
            PlacementMode.BottomEdgeAlignedLeft,
            contentW,
            estBodyH,
            scaling,
            workingAreaPx: null);
        Assert.That(leftPos.X, Is.EqualTo(400 - (int)Math.Round(margin.Left * scaling)));
        Assert.That(leftPos.Y, Is.EqualTo(expectedBottomCardY - (int)Math.Round(margin.Top * scaling)));

        var (sidePos, _) = DetachableInspectorWindow.CalculateInitialBounds(
            anchorTopLeft,
            anchorSize,
            PlacementMode.LeftEdgeAlignedTop,
            contentW,
            estBodyH,
            scaling,
            workingAreaPx: null);
        Assert.That(sidePos.X, Is.EqualTo(400 - (int)Math.Round(contentW * scaling) - (int)Math.Round(4 * scaling) - (int)Math.Round(margin.Left * scaling)));
        Assert.That(sidePos.Y, Is.EqualTo(200 - (int)Math.Round(margin.Top * scaling)));
    }

    [Test]
    public void CalculateInitialBounds_OneTimeFlipsAndClampsToWorkingArea()
    {
        var workingArea = new PixelRect(0, 0, 800, 600);
        var margin = DetachableInspectorWindow.ShadowMargin;

        // Near bottom edge -> flips above once on initial open.
        var (abovePos, _) = DetachableInspectorWindow.CalculateInitialBounds(
            new PixelPoint(300, 520),
            new Size(60, 24),
            PlacementMode.BottomEdgeAlignedRight,
            contentWidthDip: 260,
            estimatedBodyHeightDip: 200,
            desktopScaling: 1.0,
            workingAreaPx: workingArea);

        var expectedAboveCardY = 520 - (int)(200 + DetachableInspectorWindow.TitlebarHeightDip) - 4;
        Assert.That(abovePos.Y, Is.EqualTo(expectedAboveCardY - (int)margin.Top));

        // Near left edge -> flips right of anchor once on initial open.
        var (rightOfAnchorPos, _) = DetachableInspectorWindow.CalculateInitialBounds(
            new PixelPoint(20, 100),
            new Size(40, 24),
            PlacementMode.LeftEdgeAlignedTop,
            contentWidthDip: 300,
            estimatedBodyHeightDip: 200,
            desktopScaling: 1.0,
            workingAreaPx: workingArea);

        Assert.That(rightOfAnchorPos.X, Is.EqualTo(20 + 40 + 4 - (int)margin.Left));
    }

    [Test]
    public void DetachableInspectorHost_UnpinnedLightDismiss_AndPinPersistence()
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
            var anchor = new Button { Content = "Inspect" };
            var devWindow = new DevToolsWindow(session)
            {
                Width = 800,
                Height = 600,
                Content = anchor,
            };
            devWindow.Show();
            try
            {
                devWindow.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                var firstClosed = 0;
                var firstHost = DetachableInspectorHost.Show(
                    session,
                    new DetachableInspectorDescriptor
                    {
                        Title = "Brush",
                        Subtitle = "Border#Card",
                        Content = new TextBlock { Text = "First" },
                        Anchor = anchor,
                        OnClosed = () => firstClosed++,
                    });

                var firstWin = firstHost.Window;
                Assert.That(firstWin, Is.Not.Null);
                if (firstWin is null)
                {
                    return;
                }

                firstWin.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                Assert.That(firstHost.IsPinned, Is.False);
                Assert.That(firstWin.PinButton.IsVisible, Is.True);
                Assert.That(firstWin.CloseButton.IsVisible, Is.False);
                Assert.That(firstWin.Titlebar.GetVisualDescendants().OfType<global::Avalonia.Controls.Shapes.Ellipse>().Any(), Is.False);
                var pinXUnpinned = firstWin.PinButton.TranslatePoint(default, firstWin.Titlebar)?.X ?? -1;
                var titleTextBlock = firstWin.Titlebar.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(tb => tb.Text == "Brush");
                Assert.That(titleTextBlock, Is.Not.Null);
                Assert.That(pinXUnpinned, Is.GreaterThanOrEqualTo(0));
                Assert.That(pinXUnpinned, Is.LessThan(titleTextBlock?.TranslatePoint(default, firstWin.Titlebar)?.X ?? double.MaxValue));
                firstWin.SetPinned(true);
                firstWin.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                Assert.That(firstWin.CloseButton.IsVisible, Is.True);
                var pinXPinned = firstWin.PinButton.TranslatePoint(default, firstWin.Titlebar)?.X ?? -1;
                Assert.That(pinXPinned, Is.EqualTo(pinXUnpinned).Within(0.01));
                firstWin.SetPinned(false);
                firstWin.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                Assert.That(firstWin, Is.InstanceOf<IDevToolsRoot>());
                Assert.That(AvaloniaInternals.DoesBelongToDevTools(firstWin), Is.True);

                var clipHost = firstWin.GetVisualDescendants().OfType<RoundedClipBorder>().FirstOrDefault();
                Assert.That(clipHost, Is.Not.Null);
                Assert.That(clipHost?.Clip, Is.InstanceOf<RectangleGeometry>());

                // Opening a second unpinned inspector closes the first unpinned one.
                var secondClosed = 0;
                var pinnedStates = new List<bool>();
                var secondHost = DetachableInspectorHost.Show(
                    session,
                    new DetachableInspectorDescriptor
                    {
                        Title = "Padding",
                        Content = new TextBlock { Text = "Second" },
                        Anchor = anchor,
                        OnPinnedStateChanged = pinnedStates.Add,
                        OnClosed = () => secondClosed++,
                    });
                Dispatcher.UIThread.RunJobs();

                Assert.That(firstHost.IsClosed, Is.True);
                Assert.That(firstClosed, Is.EqualTo(1));
                Assert.That(secondHost.IsClosed, Is.False);

                // Deactivating while unpinned closes the window.
                secondHost.Window?.SimulateDeactivatedForTest();
                Dispatcher.UIThread.RunJobs();
                Assert.That(secondHost.IsClosed, Is.True);
                Assert.That(secondClosed, Is.EqualTo(1));

                // Pinned window shows Close button, highlights Pin, survives deactivation and new unpinned windows.
                var pinnedClosed = 0;
                var pinnedHost = DetachableInspectorHost.Show(
                    session,
                    new DetachableInspectorDescriptor
                    {
                        Title = "Effect",
                        Content = new TextBlock { Text = "Pinned" },
                        Anchor = anchor,
                        OnPinnedStateChanged = pinnedStates.Add,
                        OnClosed = () => pinnedClosed++,
                    });
                pinnedHost.SetPinned(true);
                Dispatcher.UIThread.RunJobs();

                Assert.That(pinnedHost.IsPinned, Is.True);
                Assert.That(pinnedHost.Window?.CloseButton.IsVisible, Is.True);
                Assert.That(pinnedHost.Window?.PinButton.Classes.Contains("active"), Is.True);
                Assert.That(pinnedStates, Is.EqualTo(new[] { true }));

                pinnedHost.Window?.SimulateDeactivatedForTest();
                Dispatcher.UIThread.RunJobs();
                Assert.That(pinnedHost.IsClosed, Is.False);

                var unpinnedThirdHost = DetachableInspectorHost.Show(
                    session,
                    new DetachableInspectorDescriptor
                    {
                        Title = "Transform",
                        Content = new TextBlock { Text = "Third" },
                        Anchor = anchor,
                    });
                Dispatcher.UIThread.RunJobs();
                Assert.That(pinnedHost.IsClosed, Is.False);
                Assert.That(unpinnedThirdHost.IsClosed, Is.False);

                session.DetachedInspectors.CloseAll();
                Dispatcher.UIThread.RunJobs();
                Assert.That(pinnedHost.IsClosed, Is.True);
                Assert.That(unpinnedThirdHost.IsClosed, Is.True);
                Assert.That(pinnedClosed, Is.EqualTo(1));
            }
            finally
            {
                devWindow.Close();
            }
        });
    }

    [Test]
    public void PropertyValueSourcePopover_PinnedSurvivesPaneDispose_AndHeaderClean()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var app = Application.Current;
            Assert.That(app, Is.Not.Null);
            if (app is null)
            {
                return;
            }

            var target = new TextBlock { Text = "BoundSample" };
            target.Bind(TextBlock.TextProperty, new ReflectionBinding("Text"));

            using var session = new DevToolsSession(app, new DevToolsOptions { PersistSettings = false });
            using var explorer = new PropertiesExplorerViewModel(
                target,
                "TextBlock",
                DefaultPropertyEditorRegistry.Create(),
                NullPropertyMutationRecorder.Instance,
                [],
                static () => false);
            var pane = explorer.CurrentFrame;
            Assert.That(pane, Is.Not.Null);
            if (pane is null)
            {
                return;
            }

            var paneView = new PropertyPaneView { DataContext = pane };
            var devWindow = new DevToolsWindow(session)
            {
                Width = 900,
                Height = 650,
                Content = paneView,
            };
            devWindow.Show();
            try
            {
                devWindow.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                var entry = pane.VisibleEntries.FirstOrDefault(e => ReferenceEquals(e.AvaloniaProperty, TextBlock.TextProperty));
                Assert.That(entry, Is.Not.Null);
                if (entry is null)
                {
                    return;
                }

                pane.RequestInspectValueSource(entry);
                devWindow.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                var host = paneView.ActiveValueSourcePopoverHost;
                var popoverVm = paneView.ActiveValueSourcePopoverViewModel;
                Assert.That(host, Is.Not.Null);
                Assert.That(popoverVm, Is.Not.Null);
                if (host is null || popoverVm is null || host.Window is null)
                {
                    return;
                }

                var floating = host.Window;
                floating.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                var popoverView = floating.GetVisualDescendants().OfType<PropertyValueSourcePopoverView>().FirstOrDefault();
                Assert.That(popoverView, Is.Not.Null);
                if (popoverView is null)
                {
                    return;
                }

                var popoverHeader = popoverView.GetVisualDescendants().OfType<Border>().FirstOrDefault(b => b.Classes.Contains("dev-popover-header"));
                Assert.That(popoverHeader, Is.Not.Null);
                Assert.That(popoverHeader?.GetVisualDescendants().OfType<SegmentedControl>().Any(), Is.False);
                Assert.That(popoverHeader?.GetVisualDescendants().OfType<TextBlock>().Any(tb => tb.Text == entry.Name), Is.False);
                var headerButtons = popoverHeader?.GetVisualDescendants().OfType<Button>().ToList() ?? [];
                Assert.That(headerButtons.Any(b => b.Name == "PART_CloseButton"), Is.False);
                Assert.That(headerButtons.Any(b => b.Name == "PART_PopOutButton"), Is.False);
                Assert.That(
                    headerButtons.Count(b => b.GetVisualDescendants().OfType<DevIcon>().Any(i => i.Kind == DevIconKind.Close)),
                    Is.EqualTo(0));
                Assert.That(
                    headerButtons.Count(b => b.GetVisualDescendants().OfType<DevIcon>().Any(i => i.Kind == DevIconKind.Copy)),
                    Is.EqualTo(1));

                // Switch to Edit and back via footer command (no SegmentedControl).
                popoverVm.SwitchToEditTabCommand.Execute(null);
                Assert.That(popoverVm.IsEditTab, Is.True);
                popoverVm.SwitchToSourceTabCommand.Execute(null);
                Assert.That(popoverVm.IsSourceTab, Is.True);

                // Unset AvaloniaProperty exposes hover-reveal muted "Default" source chip.
                var unsetEntry = pane.VisibleEntries.FirstOrDefault(e => e.AvaloniaProperty is not null && !e.HasSourceBadge);
                if (unsetEntry is not null)
                {
                    Assert.That(unsetEntry.ShowSourceChip, Is.True);
                    Assert.That(unsetEntry.IsDefaultSourceChip, Is.True);
                    Assert.That(unsetEntry.EffectiveSourceChipText, Is.EqualTo("Default"));
                }

                // Read-only AvaloniaProperty disables Edit expression button with ReadOnlyReason tooltip.
                var readOnlyEntry = pane.VisibleEntries.FirstOrDefault(e => e.AvaloniaProperty is { IsReadOnly: true });
                if (readOnlyEntry is not null)
                {
                    using var roVm = new OpenDevTools.Avalonia.Inspection.Properties.ValueSource.PropertyValueSourcePopoverViewModel(pane, readOnlyEntry);
                    Assert.That(roVm.CanEdit, Is.False);
                    Assert.That(roVm.EditButtonToolTip, Is.EqualTo(roVm.ReadOnlyReason));
                    Assert.That(roVm.ShowDetachButton, Is.False);
                    Assert.That(roVm.ShowClearButton, Is.False);
                }

                // Pinning keeps the window open across CloseValueSourcePopover and pane disposal.
                host.SetPinned(true);
                Dispatcher.UIThread.RunJobs();
                Assert.That(popoverVm.IsPinnedWindow, Is.True);
                Assert.That(paneView.ActiveValueSourcePopoverHost, Is.Null);
                Assert.That(paneView.ActiveValueSourcePopoverViewModel, Is.Null);

                paneView.CloseValueSourcePopover();
                Dispatcher.UIThread.RunJobs();
                Assert.That(host.IsClosed, Is.False);

                // Opening a second unpinned popover and then unpinning the first closes the second cleanly.
                if (unsetEntry is not null)
                {
                    pane.RequestInspectValueSource(unsetEntry);
                    Dispatcher.UIThread.RunJobs();
                    var secondHost = paneView.ActiveValueSourcePopoverHost;
                    Assert.That(secondHost, Is.Not.Null.And.Not.SameAs(host));
                    host.SetPinned(false);
                    Dispatcher.UIThread.RunJobs();
                    Assert.That(secondHost?.IsClosed, Is.True);
                    Assert.That(paneView.ActiveValueSourcePopoverHost, Is.SameAs(host));
                    host.SetPinned(true);
                    Dispatcher.UIThread.RunJobs();
                }

                pane.Dispose();
                Assert.DoesNotThrow(() => popoverVm.RefreshCommand.Execute(null));

                host.Close();
                Dispatcher.UIThread.RunJobs();
                Assert.That(host.IsClosed, Is.True);
            }
            finally
            {
                devWindow.Close();
            }
        });
    }

    [Test]
    public void InlineColorPickers_ToggleMutateAndCollapseSiblingsWithoutNestedFlyouts()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var target = new EditorTarget
            {
                Brush = new LinearGradientBrush
                {
                    GradientStops =
                    {
                        new GradientStop(Colors.Red, 0),
                        new GradientStop(Colors.Blue, 1),
                    },
                },
                Shadows = new BoxShadows(
                    new BoxShadow { OffsetX = 0, OffsetY = 2, Blur = 4, Color = Colors.Black },
                    [new BoxShadow { OffsetX = 0, OffsetY = 6, Blur = 12, Color = Colors.Gray }]),
                Effect = new DropShadowEffect { Color = Colors.Navy, BlurRadius = 6, OffsetX = 2, OffsetY = 2, Opacity = 0.5 },
            };

            using var explorer = new PropertiesExplorerViewModel(
                target,
                "EditorTarget",
                DefaultPropertyEditorRegistry.Create(),
                NullPropertyMutationRecorder.Instance,
                [],
                static () => false);
            var entries = explorer.NavigationFrames[0].VisibleEntries;

            PropertyEditorContext Ctx(string name)
            {
                var e = entries.First(x => x.Name == name);
                return new PropertyEditorContext(e, explorer, static () => { }, v => (e.TrySetValue(v, out var err), err));
            }

            // Brush gradient stops: mutually exclusive inline pickers & two-way sync.
            var brushVm = new BrushEditorViewModel(Ctx(nameof(EditorTarget.Brush)));
            Assert.That(brushVm.Stops.Count, Is.EqualTo(2));
            brushVm.Stops[0].ToggleColorPickerCommand.Execute(null);
            Assert.That(brushVm.Stops[0].IsColorPickerExpanded, Is.True);
            Assert.That(brushVm.Stops[0].ColorPicker, Is.Not.Null);
            Assert.That(brushVm.Stops[0].ColorPicker?.ApplyHexText("#ff00ff"), Is.True);
            Assert.That(brushVm.Stops[0].Color, Is.EqualTo(Color.FromRgb(0xFF, 0x00, 0xFF)));
            Assert.That((target.Brush as LinearGradientBrush)?.GradientStops[0].Color, Is.EqualTo(Color.FromRgb(0xFF, 0x00, 0xFF)));

            brushVm.Stops[0].Color = Color.FromRgb(0x00, 0xAA, 0x44);
            Assert.That(brushVm.Stops[0].ColorPicker?.Color, Is.EqualTo(Color.FromRgb(0x00, 0xAA, 0x44)));

            brushVm.Stops[1].ToggleColorPickerCommand.Execute(null);
            Assert.That(brushVm.Stops[0].IsColorPickerExpanded, Is.False);
            Assert.That(brushVm.Stops[1].IsColorPickerExpanded, Is.True);
            Assert.That(brushVm.Stops[1].ColorPicker, Is.Not.Null);

            // BoxShadows items: mutually exclusive inline pickers & mutation commit.
            var shadowsVm = new BoxShadowsEditorViewModel(Ctx(nameof(EditorTarget.Shadows)));
            Assert.That(shadowsVm.Items.Count, Is.EqualTo(2));
            shadowsVm.Items[0].ToggleColorPickerCommand.Execute(null);
            Assert.That(shadowsVm.Items[0].IsColorPickerExpanded, Is.True);
            Assert.That(shadowsVm.Items[0].ColorPicker?.ApplyHexText("#336699"), Is.True);
            Assert.That(shadowsVm.CurrentShadows[0].Color, Is.EqualTo(Color.FromRgb(0x33, 0x66, 0x99)));

            shadowsVm.Items[1].ToggleColorPickerCommand.Execute(null);
            Assert.That(shadowsVm.Items[0].IsColorPickerExpanded, Is.False);
            Assert.That(shadowsVm.Items[1].IsColorPickerExpanded, Is.True);

            // Effect DropShadow: inline picker toggle & commit.
            var effectVm = new EffectEditorViewModel(Ctx(nameof(EditorTarget.Effect)));
            effectVm.ToggleColorPickerCommand.Execute(null);
            Assert.That(effectVm.IsColorPickerExpanded, Is.True);
            Assert.That(effectVm.ColorPicker?.ApplyHexText("#cc3300"), Is.True);
            Assert.That(effectVm.ShadowColor, Is.EqualTo(Color.FromRgb(0xCC, 0x33, 0x00)));
            Assert.That((target.Effect as DropShadowEffect)?.Color, Is.EqualTo(Color.FromRgb(0xCC, 0x33, 0x00)));
        });
    }

    [Test]
    public void DefaultPresets_HasEightNeutralsThenEightSpectrumHues()
    {
        var presets = DevColorPickerViewModel.DefaultPresets;
        Assert.That(presets, Has.Count.EqualTo(16));
        Assert.That(presets[0].Color, Is.EqualTo(Colors.Transparent));

        // Items 1..7 are strictly neutral grayscale (R == G == B) decreasing from White to Black.
        var prevLuma = 256;
        for (var i = 1; i < 8; i++)
        {
            var c = presets[i].Color;
            var luma = (c.R + c.G + c.B) / 3;
            Assert.That(luma, Is.LessThan(prevLuma), $"Neutral preset index {i} should darken monotonically.");
            prevLuma = luma;
        }

        Assert.That(presets[1].Color, Is.EqualTo(Colors.White));
        Assert.That(presets[7].Color, Is.EqualTo(Colors.Black));

        // Items 8..15 are strictly chromatic hues (not grayscale).
        for (var i = 8; i < 16; i++)
        {
            var c = presets[i].Color;
            Assert.That(c.R == c.G && c.G == c.B, Is.False, $"Hue preset index {i} should be chromatic.");
        }
    }

    [Test]
    public void ColorSpectrumCanvas_AndCompactEffectInspector_FitTightlyWithoutClipping()
    {
        AvaloniaTestFixture.RunWithSession(session =>
        {
            var target = new EditorTarget
            {
                Brush = new SolidColorBrush(Color.FromRgb(0x28, 0x28, 0x28)),
                Effect = null,
            };

            using var explorer = new PropertiesExplorerViewModel(
                target,
                "EditorTarget",
                DefaultPropertyEditorRegistry.Create(),
                NullPropertyMutationRecorder.Instance,
                [],
                static () => false);
            var entries = explorer.NavigationFrames[0].VisibleEntries;
            PropertyEditorContext Ctx(string name)
            {
                var e = entries.First(x => x.Name == name);
                return new PropertyEditorContext(e, explorer, static () => { }, v => (e.TrySetValue(v, out var err), err));
            }

            // Verify ColorSpectrumCanvas uses >= 7px inset room inside DevColorPicker.
            var brushVm = new BrushEditorViewModel(Ctx(nameof(EditorTarget.Brush)));
            var brushView = new BrushEditorView { DataContext = brushVm };
            var brushHost = DetachableInspectorHost.Show(
                session,
                new DetachableInspectorDescriptor
                {
                    Title = "Background",
                    Subtitle = "MainWindow",
                    Content = brushView,
                    DefaultWidth = 304,
                    MinSize = new Size(280, 88),
                });
            try
            {
                brushHost.Window?.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                brushHost.Window?.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                var canvas = brushView.GetVisualDescendants().OfType<ColorSpectrumCanvas>().FirstOrDefault();
                var picker = brushView.GetVisualDescendants().OfType<DevColorPicker>().FirstOrDefault();
                Assert.That(canvas, Is.Not.Null);
                Assert.That(picker, Is.Not.Null);
                Assert.That(canvas?.Bounds.Height, Is.EqualTo(146).Within(0.5));
                Assert.That(canvas?.Margin.Left, Is.EqualTo(-7).Within(0.01));
                Assert.That(picker?.ClipToBounds, Is.False);
                Assert.That(brushView.ClipToBounds, Is.False);

                var swatches = brushView.GetVisualDescendants()
                    .OfType<Button>()
                    .Where(b => b.DataContext is ColorPresetSwatch)
                    .ToList();
                Assert.That(swatches, Has.Count.EqualTo(16));
                Assert.That(swatches[0].Bounds.Width, Is.GreaterThan(18));

                var scroll = brushHost.Window?.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
                Assert.That(scroll?.Padding, Is.EqualTo(default(Thickness)));
            }
            finally
            {
                brushHost.Close();
            }

            // Verify compact EffectEditor ("None") hugs content tightly without tall empty void.
            var effectVm = new EffectEditorViewModel(Ctx(nameof(EditorTarget.Effect)));
            var effectView = new EffectEditorView { DataContext = effectVm };
            var effectHost = DetachableInspectorHost.Show(
                session,
                new DetachableInspectorDescriptor
                {
                    Title = "BackdropEffect",
                    Subtitle = "MainWindow",
                    Content = effectView,
                    DefaultWidth = 296,
                    MinSize = new Size(276, 88),
                });
            try
            {
                effectHost.Window?.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                effectHost.Window?.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                var clipHost = effectHost.Window?.GetVisualDescendants().OfType<RoundedClipBorder>().FirstOrDefault();
                Assert.That(clipHost, Is.Not.Null);
                Assert.That(clipHost?.Bounds.Height ?? 999, Is.LessThan(150));
            }
            finally
            {
                effectHost.Close();
            }
        });
    }

    [Test]
    public void CaptureColorPolishScreenshots_WhenEnvVarSet()
    {
        var outputDir = Environment.GetEnvironmentVariable("ODT_CAPTURE_COLOR_POLISH");
        if (string.IsNullOrWhiteSpace(outputDir))
        {
            return;
        }

        Directory.CreateDirectory(outputDir);
        AvaloniaTestFixture.RunWithSession(session =>
        {
            session.Settings.Theme = DevToolsThemePreference.Dark;

            var target = new EditorTarget
            {
                Brush = new SolidColorBrush(Color.FromRgb(0x28, 0x28, 0x28)),
                Effect = null,
            };

            using var explorer = new PropertiesExplorerViewModel(
                target,
                "EditorTarget",
                DefaultPropertyEditorRegistry.Create(),
                NullPropertyMutationRecorder.Instance,
                [],
                static () => false);
            var entries = explorer.NavigationFrames[0].VisibleEntries;
            PropertyEditorContext Ctx(string name)
            {
                var e = entries.First(x => x.Name == name);
                return new PropertyEditorContext(e, explorer, static () => { }, v => (e.TrySetValue(v, out var err), err));
            }

            var brushVm = new BrushEditorViewModel(Ctx(nameof(EditorTarget.Brush)));
            var brushHost = DetachableInspectorHost.Show(
                session,
                new DetachableInspectorDescriptor
                {
                    Title = "Background",
                    Subtitle = "MainWindow",
                    Content = new BrushEditorView { DataContext = brushVm },
                    DefaultWidth = 304,
                    MinSize = new Size(280, 88),
                });
            try
            {
                if (brushHost.Window is { } win)
                {
                    FlushAndSave(win, Path.Combine(outputDir, "color_polish_after_brush_solid.png"));

                    // Also prove zero clipping on extreme top-left (White) and top-right (Red) corners.
                    brushVm.SolidColorPicker.ApplyHexText("#FFFFFF");
                    FlushAndSave(win, Path.Combine(outputDir, "color_edge_top_left_white.png"));

                    brushVm.SolidColorPicker.ApplyHexText("#FF0000");
                    FlushAndSave(win, Path.Combine(outputDir, "color_edge_top_right_red.png"));
                }
            }
            finally
            {
                brushHost.Close();
            }

            var effectVm = new EffectEditorViewModel(Ctx(nameof(EditorTarget.Effect)));
            var effectHost = DetachableInspectorHost.Show(
                session,
                new DetachableInspectorDescriptor
                {
                    Title = "BackdropEffect",
                    Subtitle = "MainWindow",
                    Content = new EffectEditorView { DataContext = effectVm },
                    DefaultWidth = 296,
                    MinSize = new Size(276, 88),
                });
            try
            {
                if (effectHost.Window is { } win)
                {
                    FlushAndSave(win, Path.Combine(outputDir, "color_polish_after_backdrop_effect.png"));
                }
            }
            finally
            {
                effectHost.Close();
            }
        });
    }

    private static void FlushAndSave(Window window, string path)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        var size = new PixelSize(
            Math.Max(1, (int)Math.Ceiling(window.Bounds.Width)),
            Math.Max(1, (int)Math.Ceiling(window.Bounds.Height)));
        using var bitmap = new RenderTargetBitmap(size, new Vector(96, 96));
        bitmap.Render(window);
        bitmap.Save(path);
    }
}
