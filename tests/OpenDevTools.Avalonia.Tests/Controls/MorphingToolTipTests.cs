using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Views;

namespace OpenDevTools.Avalonia.Tests.Controls;

[TestFixture]
public class MorphingToolTipTests
{
    private sealed class FakeMonotonicClock
    {
        public TimeSpan Now { get; private set; }

        public void Advance(double milliseconds)
        {
            Now += TimeSpan.FromMilliseconds(milliseconds);
        }
    }

    private sealed class TipViewModel : AvaloniaObject
    {
        public static readonly StyledProperty<string> LabelProperty =
            AvaloniaProperty.Register<TipViewModel, string>(nameof(Label), string.Empty);

        public string Label
        {
            get => GetValue(LabelProperty);
            set => SetValue(LabelProperty, value);
        }
    }

    [Test]
    public void Geometry_CompactControl_PlacesAboveCenter_AndFlipsBelowNearTopEdge()
    {
        var workArea = new Rect(0, 0, 800, 600);
        var cardSize = new Size(100, 28);

        var normal = MorphingToolTipGeometry.ComputeTargetPlacement(
            anchorRect: new Rect(200, 100, 40, 24),
            pointerPos: new Point(220, 112),
            cardSize: cardSize,
            explicitPlacement: null,
            horizontalOffset: 0,
            verticalOffset: 0,
            workArea: workArea);

        Assert.That(normal.Edge, Is.EqualTo(MorphingToolTipEdge.Top));
        Assert.That(normal.VisualTopLeft.X, Is.EqualTo(170).Within(0.01));
        Assert.That(normal.VisualTopLeft.Y, Is.EqualTo(100 - MorphingToolTipGeometry.DefaultGap - 28).Within(0.01));

        var nearTop = MorphingToolTipGeometry.ComputeTargetPlacement(
            anchorRect: new Rect(200, 10, 40, 24),
            pointerPos: new Point(220, 22),
            cardSize: cardSize,
            explicitPlacement: null,
            horizontalOffset: 0,
            verticalOffset: 0,
            workArea: workArea);

        Assert.That(nearTop.Edge, Is.EqualTo(MorphingToolTipEdge.Bottom));
        Assert.That(nearTop.VisualTopLeft.Y, Is.EqualTo(34 + MorphingToolTipGeometry.DefaultGap).Within(0.01));

        var nearLeft = MorphingToolTipGeometry.ComputeTargetPlacement(
            anchorRect: new Rect(0, 100, 16, 24),
            pointerPos: new Point(8, 112),
            cardSize: cardSize,
            explicitPlacement: null,
            horizontalOffset: 0,
            verticalOffset: 0,
            workArea: workArea);
        Assert.That(nearLeft.VisualTopLeft.X, Is.EqualTo(MorphingToolTipGeometry.WorkAreaPadding).Within(0.01));

        var nearRight = MorphingToolTipGeometry.ComputeTargetPlacement(
            anchorRect: new Rect(784, 100, 16, 24),
            pointerPos: new Point(792, 112),
            cardSize: cardSize,
            explicitPlacement: null,
            horizontalOffset: 0,
            verticalOffset: 0,
            workArea: workArea);
        Assert.That(nearRight.VisualTopLeft.X, Is.EqualTo(800 - MorphingToolTipGeometry.WorkAreaPadding - 100).Within(0.01));
    }

    [Test]
    public void Geometry_WideRow_AnchorsXToPointer_AndYToRowTop()
    {
        var workArea = new Rect(0, 0, 800, 600);
        var cardSize = new Size(120, 28);

        var result = MorphingToolTipGeometry.ComputeTargetPlacement(
            anchorRect: new Rect(20, 150, 500, 26),
            pointerPos: new Point(310, 162),
            cardSize: cardSize,
            explicitPlacement: null,
            horizontalOffset: 0,
            verticalOffset: 0,
            workArea: workArea);

        Assert.That(result.Edge, Is.EqualTo(MorphingToolTipEdge.Top));
        Assert.That(result.VisualTopLeft.X, Is.EqualTo(250).Within(0.01));
        Assert.That(result.VisualTopLeft.Y, Is.EqualTo(150 - MorphingToolTipGeometry.DefaultGap - 28).Within(0.01));
    }

    [Test]
    public void Geometry_LargeCanvas_AnchorsAbovePointer_AndFlipsNearEdges()
    {
        var workArea = new Rect(0, 0, 400, 300);
        var cardSize = new Size(100, 40);

        var normal = MorphingToolTipGeometry.ComputeTargetPlacement(
            anchorRect: new Rect(0, 0, 400, 200),
            pointerPos: new Point(100, 100),
            cardSize: cardSize,
            explicitPlacement: null,
            horizontalOffset: 0,
            verticalOffset: 0,
            workArea: workArea);

        Assert.That(normal.Edge, Is.EqualTo(MorphingToolTipEdge.Top));
        Assert.That(normal.VisualTopLeft.X, Is.EqualTo(100 + MorphingToolTipGeometry.PointerOffsetX).Within(0.01));
        Assert.That(normal.VisualTopLeft.Y, Is.EqualTo(100 - (MorphingToolTipGeometry.DefaultGap + 6.0) - 40).Within(0.01));

        var topRight = MorphingToolTipGeometry.ComputeTargetPlacement(
            anchorRect: new Rect(0, 0, 400, 300),
            pointerPos: new Point(360, 15),
            cardSize: cardSize,
            explicitPlacement: null,
            horizontalOffset: 0,
            verticalOffset: 0,
            workArea: workArea);

        Assert.That(topRight.Edge, Is.EqualTo(MorphingToolTipEdge.Bottom));
        Assert.That(topRight.VisualTopLeft.X, Is.EqualTo(360 - MorphingToolTipGeometry.PointerOffsetX - 100).Within(0.01));
        Assert.That(topRight.VisualTopLeft.Y, Is.EqualTo(15 + MorphingToolTipGeometry.PointerOffsetY).Within(0.01));
    }

    [Test]
    public void Geometry_ExplicitLeftWithNegativeOffset_HonorsPlacementAndOffset()
    {
        var workArea = new Rect(0, 0, 800, 600);
        var noOffset = MorphingToolTipGeometry.ComputeTargetPlacement(
            anchorRect: new Rect(300, 200, 100, 24),
            pointerPos: new Point(350, 212),
            cardSize: new Size(120, 40),
            explicitPlacement: PlacementMode.Left,
            horizontalOffset: 0,
            verticalOffset: 0,
            workArea: workArea);

        Assert.That(noOffset.Edge, Is.EqualTo(MorphingToolTipEdge.Left));
        Assert.That(noOffset.VisualTopLeft.X, Is.EqualTo(300 - MorphingToolTipGeometry.DefaultGap - 120).Within(0.01));
        Assert.That(noOffset.VisualTopLeft.Y, Is.EqualTo(212 - 20).Within(0.01));

        var result = MorphingToolTipGeometry.ComputeTargetPlacement(
            anchorRect: new Rect(300, 200, 100, 24),
            pointerPos: new Point(350, 212),
            cardSize: new Size(120, 40),
            explicitPlacement: PlacementMode.Left,
            horizontalOffset: -6,
            verticalOffset: 0,
            workArea: workArea);

        Assert.That(result.Edge, Is.EqualTo(MorphingToolTipEdge.Left));
        Assert.That(result.VisualTopLeft.X, Is.EqualTo(300 - MorphingToolTipGeometry.DefaultGap - 120 - 6).Within(0.01));
        Assert.That(result.VisualTopLeft.Y, Is.EqualTo(212 - 20).Within(0.01));
    }

    [Test]
    public void Geometry_GlideThreshold_AndDurationBounds()
    {
        Assert.That(MorphingToolTipGeometry.ShouldGlide(new Point(0, 0), new Point(260, 0)), Is.True);
        Assert.That(MorphingToolTipGeometry.ShouldGlide(new Point(0, 0), new Point(261, 0)), Is.False);

        Assert.That(MorphingToolTipGeometry.ComputeGlideDurationMs(new Point(0, 0), new Point(0, 0)), Is.EqualTo(135.0).Within(0.01));
        Assert.That(MorphingToolTipGeometry.ComputeGlideDurationMs(new Point(0, 0), new Point(1000, 0)), Is.EqualTo(175.0).Within(0.01));
    }

    [Test]
    public void ColdOpen_HonorsShowDelay_AndAnimatesIntoOpen()
    {
        WithTestHarness((window, panel, service, clock) =>
        {
            var button = CreateButton("Save", 40, 100, 60, 24, "Save file");
            ToolTip.SetShowDelay(button, 300);
            panel.Children.Add(button);
            FlushLayout(window);

            service.ProcessPointerMove(window, new Point(60, 112));
            Assert.That(service.State, Is.EqualTo(MorphingToolTipState.PendingOpen));
            Assert.That(service.IsPopupOpen, Is.False);

            clock.Advance(299);
            service.AdvanceFrame();
            Assert.That(service.State, Is.EqualTo(MorphingToolTipState.PendingOpen));
            Assert.That(service.IsPopupOpen, Is.False);

            clock.Advance(1);
            service.AdvanceFrame();
            Assert.That(service.State, Is.EqualTo(MorphingToolTipState.Opening));
            Assert.That(service.IsPopupOpen, Is.True);
            Assert.That(service.ActiveTarget, Is.SameAs(button));
            Assert.That(service.CurrentVisualBounds.Bottom, Is.LessThanOrEqualTo(100 - MorphingToolTipGeometry.DefaultGap + 1.0));
            Assert.That(service.CurrentOpacity, Is.EqualTo(0.0).Within(0.01));

            clock.Advance(60);
            service.AdvanceFrame();
            Assert.That(service.CurrentOpacity, Is.GreaterThan(0.0).And.LessThan(1.0));

            clock.Advance(80);
            service.AdvanceFrame();
            Assert.That(service.State, Is.EqualTo(MorphingToolTipState.Open));
            Assert.That(service.CurrentOpacity, Is.EqualTo(1.0).Within(0.001));
        });
    }

    [Test]
    public void ColdOpen_UsesDefault650MsDelay_WhenShowDelayNotExplicitlySet()
    {
        WithTestHarness((window, panel, service, clock) =>
        {
            var button = CreateButton("Save", 40, 100, 60, 24, "Save file");
            panel.Children.Add(button);
            FlushLayout(window);

            service.ProcessPointerMove(window, new Point(60, 112));
            Assert.That(service.State, Is.EqualTo(MorphingToolTipState.PendingOpen));

            clock.Advance(649);
            service.AdvanceFrame();
            Assert.That(service.State, Is.EqualTo(MorphingToolTipState.PendingOpen));
            Assert.That(service.IsPopupOpen, Is.False);

            clock.Advance(1);
            service.AdvanceFrame();
            Assert.That(service.State, Is.EqualTo(MorphingToolTipState.Opening));
            Assert.That(service.IsPopupOpen, Is.True);
        });
    }

    [Test]
    public void ColdOpen_ResetsDeadline_WhenPointerMovesBeyondThreshold()
    {
        WithTestHarness((window, panel, service, clock) =>
        {
            var button = CreateButton("Wide", 40, 100, 120, 24, "Wide control");
            panel.Children.Add(button);
            FlushLayout(window);

            service.ProcessPointerMove(window, new Point(50, 112));
            Assert.That(service.State, Is.EqualTo(MorphingToolTipState.PendingOpen));

            // Small <= 4 DIP jitter must not reset the pending deadline.
            clock.Advance(400);
            service.ProcessPointerMove(window, new Point(53, 112));
            service.AdvanceFrame();
            Assert.That(service.State, Is.EqualTo(MorphingToolTipState.PendingOpen));

            // Large > 4 DIP move resets the full 650ms countdown from now.
            service.ProcessPointerMove(window, new Point(90, 112));
            clock.Advance(250);
            service.AdvanceFrame();
            Assert.That(service.State, Is.EqualTo(MorphingToolTipState.PendingOpen));

            clock.Advance(399);
            service.AdvanceFrame();
            Assert.That(service.State, Is.EqualTo(MorphingToolTipState.PendingOpen));

            clock.Advance(1);
            service.AdvanceFrame();
            Assert.That(service.State, Is.EqualTo(MorphingToolTipState.Opening));
            Assert.That(service.IsPopupOpen, Is.True);
        });
    }

    [Test]
    public void WarmSwitch_DebouncesFastSweep_UntilWarmDelayElapses()
    {
        WithTestHarness((window, panel, service, clock) =>
        {
            var btnA = CreateButton("A", 30, 40, 50, 24, "Alpha");
            var btnB = CreateButton("B", 120, 40, 50, 24, "Beta");
            var btnC = CreateButton("C", 210, 40, 50, 24, "Gamma");
            ToolTip.SetShowDelay(btnA, 0);
            panel.Children.Add(btnA);
            panel.Children.Add(btnB);
            panel.Children.Add(btnC);
            FlushLayout(window);

            service.ProcessPointerMove(window, new Point(55, 52));
            clock.Advance(150);
            service.AdvanceFrame();
            Assert.That(service.ActiveTarget, Is.SameAs(btnA));

            // Sweep onto btnB and hold for 129ms -> must remain on btnA.
            service.ProcessPointerMove(window, new Point(145, 52));
            clock.Advance(129);
            service.AdvanceFrame();
            Assert.That(service.ActiveTarget, Is.SameAs(btnA));

            // Quickly sweep to btnC before 130ms -> btnB is skipped, timer restarts for btnC.
            service.ProcessPointerMove(window, new Point(235, 52));
            clock.Advance(129);
            service.AdvanceFrame();
            Assert.That(service.ActiveTarget, Is.SameAs(btnA));

            clock.Advance(1);
            service.AdvanceFrame();
            Assert.That(service.ActiveTarget, Is.SameAs(btnC));
        });
    }

    [Test]
    public void WarmSwitch_GlidesSmoothly_WithEnvelopeMorphing_AndZeroPerFrameResizes()
    {
        WithTestHarness((window, panel, service, clock) =>
        {
            var btnA = CreateButton("A", 30, 40, 50, 24, "Hi");
            var btnB = CreateButton("B", 200, 40, 60, 24, "Much longer tooltip label with extra details");
            var btnC = CreateButton("C", 380, 40, 50, 24, "Ok");
            ToolTip.SetShowDelay(btnA, 0);
            ToolTip.SetShowDelay(btnB, 0);
            ToolTip.SetShowDelay(btnC, 0);
            panel.Children.Add(btnA);
            panel.Children.Add(btnB);
            panel.Children.Add(btnC);
            FlushLayout(window);

            service.ProcessPointerMove(window, new Point(55, 52));
            clock.Advance(150);
            service.AdvanceFrame();

            Assert.That(service.IsPopupOpen, Is.True);
            var startBounds = service.CurrentVisualBounds;
            var resizesAfterOpen = service.PopupResizeCount;
            Assert.That(resizesAfterOpen, Is.EqualTo(1));

            // Grow switch A -> B: envelope expands ONCE before animation starts.
            service.ProcessPointerMove(window, new Point(230, 52));
            Assert.That(service.IsPopupOpen, Is.True);
            var resizesAfterGrowStart = service.PopupResizeCount;
            Assert.That(resizesAfterGrowStart, Is.EqualTo(2));

            var midPositions = new List<double>();
            for (var i = 0; i < 6; i++)
            {
                clock.Advance(20);
                service.AdvanceFrame();
                Assert.That(service.PopupResizeCount, Is.EqualTo(resizesAfterGrowStart), "Envelope must not resize during glide frames");
                Assert.That(service.IsPopupOpen, Is.True);
                midPositions.Add(service.CurrentVisualBounds.X);
            }

            Assert.That(midPositions.First(), Is.GreaterThan(startBounds.X));
            Assert.That(midPositions.Last(), Is.GreaterThan(midPositions.First()));

            clock.Advance(100);
            service.AdvanceFrame();
            Assert.That(service.PopupResizeCount, Is.EqualTo(resizesAfterGrowStart));
            var bBounds = service.CurrentVisualBounds;
            Assert.That(bBounds.Width, Is.GreaterThan(startBounds.Width));

            // Shrink switch B -> C: envelope stays at B size during animation, shrinks ONCE at end.
            service.ProcessPointerMove(window, new Point(405, 52));
            Assert.That(service.PopupResizeCount, Is.EqualTo(resizesAfterGrowStart));
            var bEnvelope = service.EnvelopeSize;

            clock.Advance(60);
            service.AdvanceFrame();
            Assert.That(service.EnvelopeSize, Is.EqualTo(bEnvelope));
            Assert.That(service.PopupResizeCount, Is.EqualTo(resizesAfterGrowStart));
            Assert.That(service.CurrentVisualBounds.Width, Is.LessThan(bBounds.Width));

            clock.Advance(200);
            service.AdvanceFrame();
            Assert.That(service.PopupResizeCount, Is.EqualTo(resizesAfterGrowStart + 1));
            Assert.That(service.EnvelopeSize.Width, Is.LessThan(bEnvelope.Width));
        });
    }

    [Test]
    public void MidFlightInterruption_TransitionsFromLivePosition()
    {
        WithTestHarness((window, panel, service, clock) =>
        {
            var btnA = CreateButton("A", 30, 40, 50, 24, "Alpha");
            var btnB = CreateButton("B", 220, 40, 50, 24, "Beta");
            var btnC = CreateButton("C", 400, 40, 50, 24, "Gamma");
            ToolTip.SetShowDelay(btnA, 0);
            ToolTip.SetShowDelay(btnB, 0);
            ToolTip.SetShowDelay(btnC, 0);
            panel.Children.Add(btnA);
            panel.Children.Add(btnB);
            panel.Children.Add(btnC);
            FlushLayout(window);

            service.ProcessPointerMove(window, new Point(55, 52));
            clock.Advance(150);
            service.AdvanceFrame();

            service.ProcessPointerMove(window, new Point(245, 52));
            clock.Advance(50);
            service.AdvanceFrame();
            var liveMidX = service.CurrentVisualBounds.X;

            // Interrupt toward C mid-flight.
            service.ProcessPointerMove(window, new Point(425, 52));
            clock.Advance(1);
            service.AdvanceFrame();
            Assert.That(service.ActiveTarget, Is.SameAs(btnC));
            Assert.That(service.CurrentVisualBounds.X, Is.GreaterThanOrEqualTo(liveMidX));
            Assert.That(service.IsPopupOpen, Is.True);
        });
    }

    [Test]
    public void WarmGrace_BridgesEmptyGap_AndClosesAfterExpiration()
    {
        WithTestHarness((window, panel, service, clock) =>
        {
            var btnA = CreateButton("A", 30, 40, 50, 24, "First");
            var btnB = CreateButton("B", 110, 40, 50, 24, "Second");
            ToolTip.SetShowDelay(btnA, 0);
            ToolTip.SetShowDelay(btnB, 0);
            ToolTip.SetBetweenShowDelay(btnA, 200);
            panel.Children.Add(btnA);
            panel.Children.Add(btnB);
            FlushLayout(window);

            service.ProcessPointerMove(window, new Point(55, 52));
            clock.Advance(150);
            service.AdvanceFrame();
            Assert.That(service.State, Is.EqualTo(MorphingToolTipState.Open));

            // Move into gap (95, 52) between A and B.
            service.ProcessPointerMove(window, new Point(95, 52));
            Assert.That(service.State, Is.EqualTo(MorphingToolTipState.WarmGrace));
            Assert.That(service.IsPopupOpen, Is.True);

            clock.Advance(100);
            service.AdvanceFrame();
            Assert.That(service.State, Is.EqualTo(MorphingToolTipState.WarmGrace));

            // Enter B before grace expires -> seamless warm switch.
            service.ProcessPointerMove(window, new Point(135, 52));
            Assert.That(service.ActiveTarget, Is.SameAs(btnB));
            Assert.That(service.State, Is.EqualTo(MorphingToolTipState.Open));
            Assert.That(service.IsPopupOpen, Is.True);

            // Leave B into empty space and wait past grace + close animation.
            service.ProcessPointerMove(window, new Point(500, 300));
            Assert.That(service.State, Is.EqualTo(MorphingToolTipState.WarmGrace));

            clock.Advance(250);
            service.AdvanceFrame();
            Assert.That(service.State, Is.EqualTo(MorphingToolTipState.Closing));

            clock.Advance(120);
            service.AdvanceFrame();
            Assert.That(service.State, Is.EqualTo(MorphingToolTipState.Closed));
            Assert.That(service.IsPopupOpen, Is.False);
        });
    }

    [Test]
    public void DisabledControl_RespectsShowOnDisabled_AndShowWhenTrimmed()
    {
        WithTestHarness((window, panel, service, _) =>
        {
            var disabledHidden = CreateButton("D1", 30, 40, 50, 24, "Hidden");
            disabledHidden.IsEnabled = false;
            ToolTip.SetShowDelay(disabledHidden, 0);

            var disabledShown = CreateButton("D2", 120, 40, 50, 24, "Visible reason");
            disabledShown.IsEnabled = false;
            ToolTip.SetShowOnDisabled(disabledShown, true);
            ToolTip.SetShowDelay(disabledShown, 0);

            var trimmed = new TextBlock
            {
                Text = "ExtremelyLongTextValueThatIsDefinitelyClippedInsideNarrowWidth",
                Width = 50,
                Height = 20,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            Canvas.SetLeft(trimmed, 210);
            Canvas.SetTop(trimmed, 40);
            ToolTipAssist.SetShowWhenTrimmed(trimmed, true);
            ToolTip.SetShowDelay(trimmed, 0);

            panel.Children.Add(disabledHidden);
            panel.Children.Add(disabledShown);
            panel.Children.Add(trimmed);
            FlushLayout(window);

            service.ProcessPointerMove(window, new Point(55, 52));
            Assert.That(service.IsPopupOpen, Is.False);

            service.ProcessPointerMove(window, new Point(145, 52));
            Assert.That(service.IsPopupOpen, Is.True);
            Assert.That(service.ActiveTarget, Is.SameAs(disabledShown));

            service.ProcessPointerMove(window, new Point(230, 50));
            Assert.That(service.ActiveTarget, Is.SameAs(trimmed));
            Assert.That(service.CurrentContent, Is.EqualTo(trimmed.Text));
        });
    }

    [Test]
    public void DynamicTipUpdate_EmptyTip_AndProgrammaticClose()
    {
        WithTestHarness((window, panel, service, clock) =>
        {
            var emptyBtn = CreateButton("E", 30, 40, 50, 24, string.Empty);
            ToolTip.SetShowDelay(emptyBtn, 0);

            var dynamicBtn = CreateButton("Dyn", 120, 40, 60, 24, "Step 1");
            ToolTip.SetShowDelay(dynamicBtn, 0);

            panel.Children.Add(emptyBtn);
            panel.Children.Add(dynamicBtn);
            FlushLayout(window);

            service.ProcessPointerMove(window, new Point(55, 52));
            Assert.That(service.IsPopupOpen, Is.False);

            service.ProcessPointerMove(window, new Point(150, 52));
            clock.Advance(150);
            service.AdvanceFrame();
            Assert.That(service.CurrentContent, Is.EqualTo("Step 1"));

            ToolTip.SetTip(dynamicBtn, "Step 2 updated");
            Dispatcher.UIThread.RunJobs();
            Assert.That(service.CurrentContent, Is.EqualTo("Step 2 updated"));
            Assert.That(service.IsPopupOpen, Is.True);

            // Clearing Tip transitions to WarmGrace; background Tip updates during WarmGrace/Closing must not revive it.
            ToolTip.SetTip(dynamicBtn, null);
            Dispatcher.UIThread.RunJobs();
            Assert.That(service.State, Is.EqualTo(MorphingToolTipState.WarmGrace));

            ToolTip.SetTip(dynamicBtn, "Background update during grace");
            Dispatcher.UIThread.RunJobs();
            Assert.That(service.State, Is.EqualTo(MorphingToolTipState.WarmGrace));
            Assert.That(service.CurrentContent, Is.EqualTo("Step 2 updated"));

            clock.Advance(250);
            service.AdvanceFrame();
            Assert.That(service.State, Is.EqualTo(MorphingToolTipState.Closing));

            ToolTip.SetTip(dynamicBtn, "Background update during closing");
            Dispatcher.UIThread.RunJobs();
            Assert.That(service.State, Is.EqualTo(MorphingToolTipState.Closing));
            Assert.That(service.CurrentContent, Is.EqualTo("Step 2 updated"));

            clock.Advance(120);
            service.AdvanceFrame();
            Assert.That(service.State, Is.EqualTo(MorphingToolTipState.Closed));
            Assert.That(service.IsPopupOpen, Is.False);

            // Re-open and dismiss immediately via service API.
            ToolTip.SetTip(dynamicBtn, "Step 3");
            service.ProcessPointerMove(window, new Point(150, 52));
            clock.Advance(150);
            service.AdvanceFrame();
            Assert.That(service.IsPopupOpen, Is.True);

            service.DismissImmediately();
            Assert.That(service.State, Is.EqualTo(MorphingToolTipState.Closed));
            Assert.That(service.IsPopupOpen, Is.False);
        });
    }

    [Test]
    public void PassiveDismiss_OnPressWheelDragAndDispose()
    {
        WithTestHarness((window, panel, service, _) =>
        {
            var btn = CreateButton("Btn", 40, 40, 60, 24, "Tooltip text");
            ToolTip.SetShowDelay(btn, 0);
            panel.Children.Add(btn);
            FlushLayout(window);

            // Drag (left button pressed) must suppress opening.
            service.ProcessPointerMove(window, new Point(70, 52), isMouseButtonPressed: true);
            Assert.That(service.IsPopupOpen, Is.False);

            // Normal hover opens.
            service.ProcessPointerMove(window, new Point(70, 52));
            Assert.That(service.IsPopupOpen, Is.True);

            // Press dismisses.
            service.ProcessPointerPress();
            Assert.That(service.IsPopupOpen, Is.False);

            // Re-open, wheel dismisses.
            service.ProcessPointerMove(window, new Point(70, 52));
            Assert.That(service.IsPopupOpen, Is.True);
            service.ProcessPointerWheel();
            Assert.That(service.IsPopupOpen, Is.False);

            // Re-open, dispose closes cleanly.
            service.ProcessPointerMove(window, new Point(70, 52));
            Assert.That(service.IsPopupOpen, Is.True);
            service.Dispose();
            Assert.That(service.IsPopupOpen, Is.False);
        });
    }

    [Test]
    public void DevToolsWindow_DisablesNativeToolTipService_AndRendersDevToolTipContent()
    {
        AvaloniaTestFixture.RunWithSession(session =>
        {
            var devWindow = new DevToolsWindow(session)
            {
                Width = 900,
                Height = 600,
            };
            devWindow.Show();
            try
            {
                devWindow.UpdateLayout();
                Assert.That(ToolTip.GetServiceEnabled(devWindow), Is.False);
                Assert.That(devWindow.ToolTipService, Is.Not.Null);

                var tip = new DevToolTipContent(
                    Title: "PointerPressed",
                    Description: "Routed through Button",
                    Detail: "Source: Border",
                    Tone: DevToolTipTone.Accent,
                    BadgeText: "Tunnel",
                    RoleText: "Source");

                var probe = CreateButton("Probe", 0, 0, 80, 24, tip);
                ToolTip.SetShowDelay(probe, 0);
                if (devWindow.Content is Panel rootPanel)
                {
                    rootPanel.Children.Add(probe);
                    FlushLayout(devWindow);

                    var center = probe.TranslatePoint(new Point(40, 12), devWindow);
                    Assert.That(center, Is.Not.Null);
                    devWindow.ToolTipService.ProcessPointerMove(devWindow, center ?? default);
                    devWindow.ToolTipService.AdvanceFrame();
                    FlushLayout(devWindow);

                    Assert.That(devWindow.ToolTipService.IsPopupOpen, Is.True);
                    var renderedTexts = devWindow.ToolTipService.Popup.Child?
                        .GetVisualDescendants()
                        .OfType<TextBlock>()
                        .Select(static t => t.Text)
                        .Where(static s => !string.IsNullOrEmpty(s))
                        .ToList() ?? [];

                    Assert.That(renderedTexts, Does.Contain("PointerPressed"));
                    Assert.That(renderedTexts, Does.Contain("Routed through Button"));
                    Assert.That(renderedTexts, Does.Not.Contain(tip.ToString()));
                }
            }
            finally
            {
                devWindow.Close();
            }
        });
    }

    [Test]
    public void PendingOpen_CancelsWhenTargetDetachedOrTipCleared()
    {
        WithTestHarness((window, panel, service, clock) =>
        {
            var btn = CreateButton("Temp", 40, 40, 60, 24, "Soon");
            ToolTip.SetShowDelay(btn, 300);
            panel.Children.Add(btn);
            FlushLayout(window);

            // Clearing tip while pending must cancel opening.
            service.ProcessPointerMove(window, new Point(70, 52));
            Assert.That(service.State, Is.EqualTo(MorphingToolTipState.PendingOpen));
            ToolTip.SetTip(btn, null);
            Dispatcher.UIThread.RunJobs();
            Assert.That(service.State, Is.EqualTo(MorphingToolTipState.Closed));

            clock.Advance(400);
            service.AdvanceFrame();
            Assert.That(service.IsPopupOpen, Is.False);

            // Detaching target while pending must cancel opening.
            ToolTip.SetTip(btn, "Again");
            FlushLayout(window);
            service.ProcessPointerMove(window, new Point(70, 52));
            Assert.That(service.State, Is.EqualTo(MorphingToolTipState.PendingOpen));
            panel.Children.Remove(btn);
            FlushLayout(window);
            Assert.That(service.State, Is.EqualTo(MorphingToolTipState.Closed));

            clock.Advance(400);
            service.AdvanceFrame();
            Assert.That(service.IsPopupOpen, Is.False);
        });
    }

    [Test]
    public void FarJump_SnapsWithoutDoubleEnvelopeResize()
    {
        AvaloniaTestFixture.RunWithSession(session =>
        {
            var devWindow = new DevToolsWindow(session)
            {
                Width = 900,
                Height = 600,
            };
            devWindow.Show();
            try
            {
                var canvas = new Canvas { Width = 900, Height = 500 };
                var hostPanel = new Panel { IsHitTestVisible = false };
                var rootGrid = devWindow.Content as Grid;
                Assert.That(rootGrid, Is.Not.Null);
                if (rootGrid is null)
                {
                    return;
                }

                // Far jump (> 260px) must snap and resize envelope at most once.
                Grid.SetRow(canvas, 2);
                rootGrid.Children.Add(canvas);
                rootGrid.Children.Add(hostPanel);
                var clock = new FakeMonotonicClock();
                using var service = new MorphingToolTipService(devWindow, hostPanel, monotonicClock: () => clock.Now);

                var leftBtn = CreateButton("Left", 20, 40, 50, 24, "A");
                var farRightBtn = CreateButton("Far", 780, 40, 80, 24, "Much wider tooltip after a far jump across the window");
                ToolTip.SetShowDelay(leftBtn, 0);
                ToolTip.SetShowDelay(farRightBtn, 0);
                canvas.Children.Add(leftBtn);
                canvas.Children.Add(farRightBtn);
                FlushLayout(devWindow);

                var leftPt = leftBtn.TranslatePoint(new Point(25, 12), devWindow) ?? default;
                var farPt = farRightBtn.TranslatePoint(new Point(40, 12), devWindow) ?? default;
                service.ProcessPointerMove(devWindow, leftPt);
                clock.Advance(150);
                service.AdvanceFrame();
                var resizesBeforeJump = service.PopupResizeCount;

                service.ProcessPointerMove(devWindow, farPt);
                Assert.That(service.State, Is.EqualTo(MorphingToolTipState.Opening));
                Assert.That(service.PopupResizeCount, Is.EqualTo(resizesBeforeJump + 1));

                clock.Advance(200);
                service.AdvanceFrame();
                Assert.That(service.State, Is.EqualTo(MorphingToolTipState.Open));
                Assert.That(service.PopupResizeCount, Is.EqualTo(resizesBeforeJump + 1));

                rootGrid.Children.Remove(canvas);
                rootGrid.Children.Remove(hostPanel);
            }
            finally
            {
                devWindow.Close();
            }
        });
    }

    [Test]
    public void MonospaceSwitch_AppliesStyleBeforeMeasure_AndDoesNotWrapDetailLine()
    {
        AvaloniaTestFixture.RunWithSession(session =>
        {
            var devWindow = new DevToolsWindow(session)
            {
                Width = 900,
                Height = 600,
            };
            devWindow.Show();
            try
            {
                var rootGrid = devWindow.Content as Grid;
                Assert.That(rootGrid, Is.Not.Null);
                if (rootGrid is null)
                {
                    return;
                }

                var canvas = new Canvas { Width = 900, Height = 500 };
                var hostPanel = new Panel { IsHitTestVisible = false };
                Grid.SetRow(canvas, 2);
                rootGrid.Children.Add(canvas);
                rootGrid.Children.Add(hostPanel);

                var clock = new FakeMonotonicClock();
                using var service = new MorphingToolTipService(devWindow, hostPanel, monotonicClock: () => clock.Now);

                var nonMonoTip = new DevToolTipContent(
                    Title: "TopLevelHost",
                    Detail: "Source not available",
                    BadgeText: "Tunnel ↓",
                    IsDetailMonospace: false);
                var monoTip = new DevToolTipContent(
                    Title: "MainWindow",
                    Detail: "MainWindow.axaml.cs:7,5",
                    BadgeText: "Tunnel ↓",
                    IsDetailMonospace: true);

                var rowA = CreateButton("RowA", 100, 40, 120, 24, nonMonoTip);
                var rowB = CreateButton("RowB", 100, 68, 120, 24, monoTip);
                ToolTip.SetShowDelay(rowA, 0);
                canvas.Children.Add(rowA);
                canvas.Children.Add(rowB);
                FlushLayout(devWindow);

                var ptA = rowA.TranslatePoint(new Point(60, 12), devWindow) ?? default;
                var ptB = rowB.TranslatePoint(new Point(60, 12), devWindow) ?? default;

                service.ProcessPointerMove(devWindow, ptA);
                clock.Advance(160);
                service.AdvanceFrame();
                FlushLayout(devWindow);

                service.ProcessPointerMove(devWindow, ptB);
                clock.Advance(220);
                service.AdvanceFrame();
                FlushLayout(devWindow);

                var detailTextBlock = service.CurrentScope
                    .GetVisualDescendants()
                    .OfType<TextBlock>()
                    .FirstOrDefault(static tb => tb.Text == "MainWindow.axaml.cs:7,5");
                Assert.That(detailTextBlock, Is.Not.Null);
                Assert.That(detailTextBlock?.TextLayout.TextLines.Count, Is.EqualTo(1));

                rootGrid.Children.Remove(canvas);
                rootGrid.Children.Remove(hostPanel);
            }
            finally
            {
                devWindow.Close();
            }
        });
    }

    [Test]
    public void WarmSwitch_KeepsOutgoingAndIncomingArrangedAtOwnSizesDuringMorph()
    {
        WithTestHarness((window, panel, service, clock) =>
        {
            var btnA = CreateButton("A", 30, 40, 50, 24, "Hi");
            var btnB = CreateButton("B", 200, 40, 60, 24, "Much longer tooltip label with extra details");
            ToolTip.SetShowDelay(btnA, 0);
            ToolTip.SetShowDelay(btnB, 0);
            panel.Children.Add(btnA);
            panel.Children.Add(btnB);
            FlushLayout(window);

            service.ProcessPointerMove(window, new Point(55, 52));
            clock.Advance(150);
            service.AdvanceFrame();
            FlushLayout(window);

            var oldCardWidth = service.CurrentVisualBounds.Width;
            var oldInnerSize = service.CurrentContentInnerSize;

            service.ProcessPointerMove(window, new Point(230, 52));
            var newInnerSize = service.CurrentContentInnerSize;

            clock.Advance(40);
            service.AdvanceFrame();
            FlushLayout(window);

            var midCardWidth = service.CurrentVisualBounds.Width;
            var newCardWidth = newInnerSize.Width + 2.0;

            Assert.That(midCardWidth, Is.GreaterThan(oldCardWidth).And.LessThan(newCardWidth));
            Assert.That(service.OutgoingScope.IsVisible, Is.True);
            Assert.That(service.OutgoingScope.Bounds.Width, Is.EqualTo(oldInnerSize.Width).Within(0.5));
            Assert.That(service.OutgoingScope.Bounds.Height, Is.EqualTo(oldInnerSize.Height).Within(0.5));
            Assert.That(service.CurrentScope.Bounds.Width, Is.EqualTo(newInnerSize.Width).Within(0.5));
            Assert.That(service.CurrentScope.Bounds.Height, Is.EqualTo(newInnerSize.Height).Within(0.5));
        });
    }

    [Test]
    public void VisualTipSwitch_DoesNotThrowDuplicateParentError_AndFadesIncoming()
    {
        WithTestHarness((window, panel, service, clock) =>
        {
            var btnA = CreateButton("A", 30, 120, 50, 24, new TextBlock { Text = "First visual tip" });
            var btnB = CreateButton("B", 160, 120, 50, 24, new TextBlock { Text = "Second visual tip" });
            ToolTip.SetShowDelay(btnA, 0);
            ToolTip.SetShowDelay(btnB, 0);
            panel.Children.Add(btnA);
            panel.Children.Add(btnB);
            FlushLayout(window);

            service.ProcessPointerMove(window, new Point(55, 132));
            clock.Advance(150);
            service.AdvanceFrame();
            FlushLayout(window);
            Assert.That(service.IsPopupOpen, Is.True);

            service.ProcessPointerMove(window, new Point(185, 132));
            Assert.That(service.IsPopupOpen, Is.True);
            Assert.That(service.OutgoingScope.IsVisible, Is.False);
            Assert.That(service.CurrentScope.Opacity, Is.EqualTo(0.0).Within(0.01));

            clock.Advance(40);
            service.AdvanceFrame();
            Assert.That(service.CurrentScope.Opacity, Is.GreaterThan(0.0).And.LessThan(1.0));

            clock.Advance(100);
            service.AdvanceFrame();
            Assert.That(service.CurrentScope.Opacity, Is.EqualTo(1.0).Within(0.001));

            service.ProcessPointerMove(window, new Point(55, 132));
            clock.Advance(200);
            service.AdvanceFrame();
            Assert.That(service.IsPopupOpen, Is.True);
        });
    }

    [Test]
    public void DataContextBindingAndDynamicResize_InheritsTargetDataContext_AndAnimatesCardSize()
    {
        WithTestHarness((window, panel, service, clock) =>
        {
            window.DataContext = new TipViewModel { Label = "Window scope" };
            var targetVm = new TipViewModel { Label = "Hi" };

            var tipTextBlock = new TextBlock();
            tipTextBlock.Bind(TextBlock.TextProperty, new Binding(nameof(TipViewModel.Label)));

            var button = CreateButton("Item", 120, 160, 60, 24, tipTextBlock);
            button.DataContext = targetVm;
            ToolTip.SetShowDelay(button, 0);
            panel.Children.Add(button);
            FlushLayout(window);

            service.ProcessPointerMove(window, new Point(150, 172));
            clock.Advance(150);
            service.AdvanceFrame();
            FlushLayout(window);

            Assert.That(service.IsPopupOpen, Is.True);
            Assert.That(tipTextBlock.Text, Is.EqualTo("Hi"));
            var initialWidth = service.CurrentVisualBounds.Width;

            targetVm.Label = "Much longer dynamically updated tooltip text value";
            FlushLayout(window);
            clock.Advance(40);
            service.AdvanceFrame();
            var midWidth = service.CurrentVisualBounds.Width;
            Assert.That(midWidth, Is.GreaterThan(initialWidth));

            clock.Advance(220);
            service.AdvanceFrame();
            FlushLayout(window);

            Assert.That(tipTextBlock.Text, Is.EqualTo(targetVm.Label));
            Assert.That(service.CurrentVisualBounds.Width, Is.GreaterThan(initialWidth + 40));
        });
    }

    [Test]
    public void DynamicResize_DuringWarmMorph_RetargetsAndSettlesToUpdatedSize()
    {
        WithTestHarness((window, panel, service, clock) =>
        {
            var targetVm = new TipViewModel { Label = "B" };
            var tipB = new TextBlock();
            tipB.Bind(TextBlock.TextProperty, new Binding(nameof(TipViewModel.Label)));

            var btnA = CreateButton("A", 80, 160, 50, 24, "A");
            var btnB = CreateButton("B", 160, 160, 50, 24, tipB);
            btnB.DataContext = targetVm;
            ToolTip.SetShowDelay(btnA, 0);
            ToolTip.SetShowDelay(btnB, 0);
            panel.Children.Add(btnA);
            panel.Children.Add(btnB);
            FlushLayout(window);

            service.ProcessPointerMove(window, new Point(105, 172));
            clock.Advance(150);
            service.AdvanceFrame();
            FlushLayout(window);
            var initialWidth = service.CurrentVisualBounds.Width;

            service.ProcessPointerMove(window, new Point(185, 172));
            FlushLayout(window);
            targetVm.Label = "Expanded content arriving while morph animation is still running";
            FlushLayout(window);
            clock.Advance(260);
            service.AdvanceFrame();
            FlushLayout(window);

            Assert.That(tipB.Text, Is.EqualTo(targetVm.Label));
            Assert.That(service.CurrentVisualBounds.Width, Is.GreaterThan(initialWidth + 80));
        });
    }

    [Test]
    public void ToolTipAssist_ContentTemplate_Padding_MaxHeight_WorkAndCoalesceUpdates()
    {
        WithTestHarness((window, panel, service, clock) =>
        {
            var sharedTemplate = new FuncDataTemplate<TipViewModel?>((vm, _) => new TextBlock { Text = vm?.Label });
            var vmA = new TipViewModel { Label = "Template A" };
            var vmB = new TipViewModel { Label = "Template B" };

            var btnA = CreateButton("A", 60, 160, 50, 24, vmA);
            var btnB = CreateButton("B", 130, 160, 50, 24, vmB);
            var btnC = CreateButton("C", 200, 160, 50, 24, "Plain C");
            ToolTipAssist.SetContentTemplate(btnA, sharedTemplate);
            ToolTipAssist.SetContentTemplate(btnB, sharedTemplate);
            ToolTip.SetShowDelay(btnA, 0);
            ToolTip.SetShowDelay(btnB, 0);
            ToolTip.SetShowDelay(btnC, 0);

            var tallText = string.Join('\n', Enumerable.Range(1, 20).Select(static i => $"Line {i}"));
            var btnTall = CreateButton("Tall", 270, 160, 50, 24, tallText);
            ToolTipAssist.SetMaxHeight(btnTall, 64);
            ToolTip.SetShowDelay(btnTall, 0);

            panel.Children.Add(btnA);
            panel.Children.Add(btnB);
            panel.Children.Add(btnC);
            panel.Children.Add(btnTall);
            FlushLayout(window);

            service.ProcessPointerMove(window, new Point(85, 172));
            clock.Advance(150);
            service.AdvanceFrame();
            FlushLayout(window);
            Assert.That(service.IsPopupOpen, Is.True);
            Assert.That(
                service.CurrentScope.GetVisualDescendants().OfType<TextBlock>().Select(static t => t.Text),
                Does.Contain("Template A"));

            var baseWidth = service.CurrentVisualBounds.Width;
            var baseHeight = service.CurrentVisualBounds.Height;
            ToolTipAssist.SetPadding(btnA, new Thickness(20, 14));
            Dispatcher.UIThread.RunJobs();
            clock.Advance(220);
            service.AdvanceFrame();
            FlushLayout(window);
            Assert.That(service.CurrentVisualBounds.Width, Is.GreaterThan(baseWidth + 16));
            Assert.That(service.CurrentVisualBounds.Height, Is.GreaterThan(baseHeight + 12));

            service.ProcessPointerMove(window, new Point(155, 172));
            clock.Advance(220);
            service.AdvanceFrame();
            FlushLayout(window);
            Assert.That(
                service.CurrentScope.GetVisualDescendants().OfType<TextBlock>().Select(static t => t.Text),
                Does.Contain("Template B"));

            service.ProcessPointerMove(window, new Point(225, 172));
            clock.Advance(220);
            service.AdvanceFrame();
            FlushLayout(window);
            var cTexts = service.CurrentScope.GetVisualDescendants().OfType<TextBlock>().Select(static t => t.Text).ToList();
            Assert.That(cTexts, Does.Contain("Plain C"));
            Assert.That(cTexts, Does.Not.Contain("Template B"));

            service.ProcessPointerMove(window, new Point(295, 172));
            clock.Advance(220);
            service.AdvanceFrame();
            FlushLayout(window);
            Assert.That(service.CurrentVisualBounds.Height, Is.LessThanOrEqualTo(64.0 + 0.1));
        });
    }

    [Test]
    public void AnchorRectMoved_RepositionsOpenToolTip()
    {
        WithTestHarness((window, panel, service, clock) =>
        {
            var btn = CreateButton("Move", 40, 120, 60, 24, "Follow me");
            ToolTip.SetShowDelay(btn, 0);
            panel.Children.Add(btn);
            FlushLayout(window);

            service.ProcessPointerMove(window, new Point(70, 132));
            clock.Advance(150);
            service.AdvanceFrame();
            FlushLayout(window);
            var initialX = service.CurrentVisualBounds.X;

            Canvas.SetLeft(btn, 180);
            FlushLayout(window);
            service.ProcessPointerMove(window, new Point(210, 132));
            clock.Advance(220);
            service.AdvanceFrame();
            FlushLayout(window);

            Assert.That(service.CurrentVisualBounds.X, Is.GreaterThan(initialX + 100));
        });
    }

    [Test]
    public void OwnerWindowMinimizedOrHidden_Dismisses_AndDisposeRestoresServiceEnabled()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var canvas = new Canvas { Width = 600, Height = 400 };
            var hostPanel = new Panel { IsHitTestVisible = false };
            var window = new Window
            {
                Width = 600,
                Height = 400,
                Content = new Grid { Children = { canvas, hostPanel } },
            };

            var clock = new FakeMonotonicClock();
            var btn = CreateButton("Tip", 40, 100, 60, 24, "Hello");
            ToolTip.SetShowDelay(btn, 0);
            canvas.Children.Add(btn);

            window.Show();
            try
            {
                Assert.That(window.IsSet(ToolTip.ServiceEnabledProperty), Is.False);
                Assert.That(ToolTip.GetServiceEnabled(window), Is.True);

                using (var service = new MorphingToolTipService(window, hostPanel, monotonicClock: () => clock.Now))
                {
                    Assert.That(ToolTip.GetServiceEnabled(window), Is.False);
                    FlushLayout(window);

                    service.ProcessPointerMove(window, new Point(70, 112));
                    clock.Advance(150);
                    service.AdvanceFrame();
                    Assert.That(service.IsPopupOpen, Is.True);

                    window.WindowState = WindowState.Minimized;
                    Assert.That(service.IsPopupOpen, Is.False);
                    Assert.That(service.State, Is.EqualTo(MorphingToolTipState.Closed));

                    window.WindowState = WindowState.Normal;
                    service.ProcessPointerMove(window, new Point(70, 112));
                    clock.Advance(150);
                    service.AdvanceFrame();
                    Assert.That(service.IsPopupOpen, Is.True);

                    window.IsVisible = false;
                    Assert.That(service.IsPopupOpen, Is.False);
                    Assert.That(service.State, Is.EqualTo(MorphingToolTipState.Closed));
                }

                Assert.That(window.IsSet(ToolTip.ServiceEnabledProperty), Is.False);
                Assert.That(ToolTip.GetServiceEnabled(window), Is.True);

                ToolTip.SetServiceEnabled(window, true);
                using (new MorphingToolTipService(window, hostPanel, monotonicClock: () => clock.Now))
                {
                    Assert.That(ToolTip.GetServiceEnabled(window), Is.False);
                }

                Assert.That(window.IsSet(ToolTip.ServiceEnabledProperty), Is.True);
                Assert.That(ToolTip.GetServiceEnabled(window), Is.True);
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static void FlushLayout(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
    }

    private static Button CreateButton(string text, double left, double top, double width, double height, object tip)
    {
        var button = new Button
        {
            Content = text,
            Width = width,
            Height = height,
        };
        Canvas.SetLeft(button, left);
        Canvas.SetTop(button, top);
        ToolTip.SetTip(button, tip);
        return button;
    }

    private static void WithTestHarness(Action<Window, Canvas, MorphingToolTipService, FakeMonotonicClock> test)
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var canvas = new Canvas
            {
                Width = 600,
                Height = 400,
            };
            var hostPanel = new Panel { IsHitTestVisible = false };
            var root = new Grid
            {
                Children = { canvas, hostPanel },
            };
            var window = new Window
            {
                Width = 600,
                Height = 400,
                Content = root,
            };
            ToolTip.SetServiceEnabled(window, false);

            var clock = new FakeMonotonicClock();
            using var service = new MorphingToolTipService(window, hostPanel, monotonicClock: () => clock.Now);

            window.Show();
            try
            {
                FlushLayout(window);
                test(window, canvas, service, clock);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void KeyDown_DismissesOnEscapeOrTyping_ButIgnoresPureCtrl()
    {
        WithTestHarness((window, canvas, service, clock) =>
        {
            var btn = new Button { Content = "Tip", Width = 80, Height = 28 };
            ToolTip.SetTip(btn, "Hello Tooltip");
            ToolTip.SetShowDelay(btn, 0);
            Canvas.SetLeft(btn, 20);
            Canvas.SetTop(btn, 20);
            canvas.Children.Add(btn);
            FlushLayout(window);

            service.ProcessPointerMove(window, new Point(40, 34));
            Assert.That(service.State, Is.EqualTo(MorphingToolTipState.Opening));

            // Pure Ctrl press (Pause Live Refresh) must NOT dismiss the tooltip.
            window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.LeftCtrl });
            Assert.That(service.State, Is.EqualTo(MorphingToolTipState.Opening));

            // Escape immediately dismisses the tooltip.
            window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
            Assert.That(service.State, Is.EqualTo(MorphingToolTipState.Closed));

            // Non-modifier typing key also dismisses an open tooltip.
            service.ProcessPointerMove(window, new Point(40, 34));
            clock.Advance(200);
            service.AdvanceFrame();
            Assert.That(service.State, Is.EqualTo(MorphingToolTipState.Open));

            window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.A });
            Assert.That(service.State, Is.EqualTo(MorphingToolTipState.Closed));
        });
    }

    [Test]
    public void WarmSwitch_DuringClosingFade_StillOpensNewTargetAfterWarmDelay()
    {
        WithTestHarness((window, panel, service, clock) =>
        {
            var btnA = CreateButton("A", 30, 120, 50, 24, "Tip A");
            var btnB = CreateButton("B", 160, 120, 50, 24, "Tip B");
            ToolTip.SetShowDelay(btnA, 0);
            // Leave btnB with default ShowDelay so warm switch uses DefaultWarmSwitchDelayMs (130ms).
            panel.Children.Add(btnA);
            panel.Children.Add(btnB);
            FlushLayout(window);

            service.ProcessPointerMove(window, new Point(55, 132));
            clock.Advance(150);
            service.AdvanceFrame();
            FlushLayout(window);
            Assert.That(service.IsPopupOpen, Is.True);
            Assert.That(service.State, Is.EqualTo(MorphingToolTipState.Open));

            // Move to empty space and advance past WarmGrace (220ms) into Closing fade (95ms).
            service.ProcessPointerMove(window, new Point(500, 350));
            clock.Advance(230);
            service.AdvanceFrame();
            Assert.That(service.State, Is.EqualTo(MorphingToolTipState.Closing));

            clock.Advance(40);
            service.AdvanceFrame();
            Assert.That(service.State, Is.EqualTo(MorphingToolTipState.Closing));

            // Hover btnB mid-close fade; old fade must not cancel the 130ms warm-switch delay.
            service.ProcessPointerMove(window, new Point(185, 132));
            Assert.That(service.State, Is.EqualTo(MorphingToolTipState.PendingOpen));

            clock.Advance(100);
            service.AdvanceFrame();
            Assert.That(service.IsPopupOpen, Is.False);
            Assert.That(service.State, Is.EqualTo(MorphingToolTipState.PendingOpen));

            clock.Advance(50);
            service.AdvanceFrame();
            FlushLayout(window);
            Assert.That(service.IsPopupOpen, Is.True);
            Assert.That(
                service.CurrentScope.GetVisualDescendants().OfType<TextBlock>().Select(static t => t.Text),
                Does.Contain("Tip B"));
        });
    }
}
