using System.Diagnostics;
using Avalonia.Animation;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Controls.Templates;
using Avalonia.Input.Raw;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenDevTools.Avalonia.Common;
using OpenDevTools.Avalonia.Internals;

namespace OpenDevTools.Avalonia.Controls;

internal enum MorphingToolTipState
{
    Closed,
    PendingOpen,
    Opening,
    Open,
    WarmGrace,
    Closing,
}

/// <summary>
/// Window-scoped independent-<see cref="Popup"/> tooltip and non-focus-stealing HoverCard service.
/// Reuses standard <see cref="ToolTip"/> attached properties while rendering inside a single persistent
/// <see cref="Popup"/> whose envelope resizes only at start/end of morph transitions (avoiding per-frame OS window resizes).
/// </summary>
internal sealed class MorphingToolTipService : IDisposable
{
    private const double DefaultMaxWidth = 360.0;
    private const double MinCardWidth = 24.0;
    private const double MinCardHeight = 20.0;
    private const double MaxCardHeight = 600.0;
    private const double DefaultWarmGraceMs = 220.0;
    private const double OpenAnimationDurationMs = 120.0;
    private const double CloseAnimationDurationMs = 95.0;
    private const double CrossFadeDurationMs = 95.0;
    private const double MicroSlideDistance = 4.0;
    private const double OpenScaleFrom = 0.95;
    private const double CloseScaleTo = 0.97;
    private const double SizeEpsilon = 0.1;

    private static readonly Thickness ShadowMargin = new(12, 8, 12, 16);
    private static readonly Thickness ContentPadding = new(8, 5);
    private const RawInputModifiers AnyMouseButtonMask =
        RawInputModifiers.LeftMouseButton | RawInputModifiers.RightMouseButton | RawInputModifiers.MiddleMouseButton;

    private readonly Window _ownerWindow;
    private readonly Panel _popupHostPanel;
    private readonly IClock? _realClock;
    private readonly Func<TimeSpan> _monotonicClock;
    private readonly Stopwatch _stopwatch = Stopwatch.StartNew();
    private readonly CompositeDisposable _subscriptions = new();
    private readonly DispatcherTimer _stateTimer;

    private readonly Popup _popup;
    private readonly Panel _envelopeRoot;
    private readonly Border _shadowHost;
    private readonly DevToolTipSurface _chromeBorder;
    private readonly ContentPresenter _outgoingPresenter;
    private readonly ContentPresenter _currentPresenter;
    private readonly ScaleTransform _cardScale;
    private readonly TranslateTransform _cardMicroOffset;

    private MorphingToolTipState _state = MorphingToolTipState.Closed;
    private TopLevel? _currentAnchorRoot;
    private Control? _trackedTarget;
    private Control? _activeTarget;
    private Control? _pendingTarget;
    private TopLevel? _pendingRoot;
    private object? _pendingContent;
    private Point _pendingPointerPos;

    private object? _currentContent;
    private bool _isInteractive;
    private bool _isPointerOverPopup;
    private Point _lastPointerPos;
    private Point _exitPointInRoot;
    private bool _hasExitPoint;
    private MorphingToolTipEdge _currentEdge = MorphingToolTipEdge.Bottom;

    private Size _envelopeSize;
    private Point _currentVisualTopLeft;
    private Size _currentCardSize;
    private Size _currentContentInnerSize;

    private bool _hasActiveAnimation;
    private bool _isAnimatingGeometry;
    private bool _isAnimatingFade;
    private bool _isAnimatingCrossFade;
    private TimeSpan _geometryAnimStart;
    private double _geometryAnimDurationMs;
    private Point _fromVisualTopLeft;
    private Point _toVisualTopLeft;
    private Size _fromCardSize;
    private Size _toCardSize;

    private TimeSpan _fadeAnimStart;
    private double _fadeAnimDurationMs;
    private double _fromOpacity;
    private double _toOpacity;
    private double _fromScale;
    private double _toScale;
    private Point _fromMicroOffset;
    private Point _toMicroOffset;

    private TimeSpan _crossFadeStart;
    private bool _hasScheduledDeadline;
    private TimeSpan _scheduledDeadline;
    private bool _rafPending;
    private bool _isDisposed;

    public MorphingToolTipService(
        Window ownerWindow,
        Panel popupHostPanel,
        IClock? realClock = null,
        Func<TimeSpan>? monotonicClock = null)
    {
        _ownerWindow = ownerWindow ?? throw new ArgumentNullException(nameof(ownerWindow));
        _popupHostPanel = popupHostPanel ?? throw new ArgumentNullException(nameof(popupHostPanel));
        _realClock = realClock;
        _monotonicClock = monotonicClock ?? (() => _stopwatch.Elapsed);

        _cardScale = new ScaleTransform(1.0, 1.0);
        _cardMicroOffset = new TranslateTransform(0.0, 0.0);

        _outgoingPresenter = new ContentPresenter
        {
            Padding = ContentPadding,
            IsHitTestVisible = false,
            IsVisible = false,
            Focusable = false,
            VerticalAlignment = VerticalAlignment.Stretch,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        TextBlock.SetTextWrapping(_outgoingPresenter, TextWrapping.Wrap);

        _currentPresenter = new ContentPresenter
        {
            Padding = ContentPadding,
            Focusable = false,
            VerticalAlignment = VerticalAlignment.Stretch,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        TextBlock.SetTextWrapping(_currentPresenter, TextWrapping.Wrap);

        var contentLayer = new MorphContentPanel
        {
            Focusable = false,
            Children = { _outgoingPresenter, _currentPresenter },
        };

        if (_ownerWindow.TryFindResource("DevToolTipContentTemplate", out var resource) && resource is IDataTemplate template)
        {
            contentLayer.DataTemplates.Add(template);
        }

        _chromeBorder = new DevToolTipSurface
        {
            ClipToBounds = true,
            Focusable = false,
            IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Child = contentLayer,
        };

        var transformGroup = new TransformGroup();
        transformGroup.Children.Add(_cardScale);
        transformGroup.Children.Add(_cardMicroOffset);

        _shadowHost = new Border
        {
            Margin = ShadowMargin,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            RenderTransformOrigin = RelativePoint.Center,
            RenderTransform = transformGroup,
            Focusable = false,
            IsHitTestVisible = false,
            Child = _chromeBorder,
        };
        _shadowHost.Classes.Add("dev-tooltip-shadow");

        _envelopeRoot = new Panel
        {
            Background = Brushes.Transparent,
            IsHitTestVisible = false,
            Focusable = false,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Children = { _shadowHost },
        };

        _popup = new Popup
        {
            Placement = PlacementMode.AnchorAndGravity,
            PlacementAnchor = PopupAnchor.TopLeft,
            PlacementGravity = PopupGravity.BottomRight,
            PlacementConstraintAdjustment = PopupPositionerConstraintAdjustment.None,
            PlacementRect = new Rect(0, 0, 1, 1),
            PlacementTarget = _ownerWindow,
            IsLightDismissEnabled = false,
            TakesFocusFromNativeControl = false,
            WindowManagerAddShadowHint = false,
            IsHitTestVisible = false,
            Focusable = false,
            Child = _envelopeRoot,
        };
        _currentAnchorRoot = _ownerWindow;

        _popupHostPanel.Children.Add(_popup);

        _stateTimer = new DispatcherTimer(DispatcherPriority.Input);
        _stateTimer.Tick += OnStateTimerTick;

        _popup.Opened += OnPopupOpened;
        _ownerWindow.Deactivated += OnOwnerWindowDeactivated;
        _ownerWindow.PositionChanged += OnOwnerWindowPositionChanged;

        if (AvaloniaInternals.GetInputManager() is { } inputManager)
        {
            _subscriptions.Add(inputManager.Process.Subscribe(OnInputProcess));
        }
    }

    internal MorphingToolTipState State => _state;

    internal Control? ActiveTarget => _activeTarget;

    internal object? CurrentContent => _currentContent;

    internal bool IsPopupOpen => _popup.IsOpen;

    internal bool IsInteractive => _isInteractive;

    internal Rect CurrentVisualBounds => new(_currentVisualTopLeft, _currentCardSize);

    internal Size EnvelopeSize => _envelopeSize;

    internal int PopupResizeCount { get; private set; }

    internal Popup Popup => _popup;

    internal Control OutgoingPresenter => _outgoingPresenter;

    internal Control CurrentPresenter => _currentPresenter;

    internal Size CurrentContentInnerSize => _currentContentInnerSize;

    internal double CurrentOpacity => _shadowHost.Opacity;

    internal void ProcessPointerMove(TopLevel root, Point position, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        if (_isDisposed)
        {
            return;
        }

        if ((modifiers & AnyMouseButtonMask) != 0)
        {
            DismissImmediately();
            return;
        }

        _lastPointerPos = position;

        if (_isInteractive && _popup.IsOpen && _activeTarget is not null && ReferenceEquals(root, _currentAnchorRoot))
        {
            var anchorBounds = GetAnchorRectInRoot(_activeTarget, root);
            if (!anchorBounds.Contains(position))
            {
                if (CurrentVisualBounds.Contains(position))
                {
                    ProcessOwnPopupPointerMove();
                    return;
                }

                if (!_hasExitPoint)
                {
                    _exitPointInRoot = position;
                    _hasExitPoint = true;
                }

                if (_state is MorphingToolTipState.Opening or MorphingToolTipState.Open or MorphingToolTipState.WarmGrace or MorphingToolTipState.Closing
                    && MorphingToolTipGeometry.IsPointInSafeTriangle(position, _exitPointInRoot, CurrentVisualBounds))
                {
                    if (_state != MorphingToolTipState.WarmGrace)
                    {
                        EnterWarmGrace(GetGraceDelayMs(_activeTarget));
                    }
                    else
                    {
                        ScheduleDeadline(_monotonicClock() + TimeSpan.FromMilliseconds(GetGraceDelayMs(_activeTarget)));
                    }

                    return;
                }
            }
            else
            {
                _hasExitPoint = false;
            }
        }

        var resolved = ResolveTargetAt(root, position);
        if (resolved is null)
        {
            HandleNoTarget();
            return;
        }

        var (target, content, isInteractive) = resolved.Value;
        HandleResolvedTarget(root, target, content, isInteractive, position);
    }

    internal void ProcessPointerLeave(TopLevel root, Point position)
    {
        if (_isDisposed)
        {
            return;
        }

        if (_isInteractive && _popup.IsOpen && ReferenceEquals(root, _currentAnchorRoot))
        {
            _exitPointInRoot = position;
            _hasExitPoint = true;
            if (_state is MorphingToolTipState.Opening or MorphingToolTipState.Open)
            {
                EnterWarmGrace(GetGraceDelayMs(_activeTarget));
            }

            return;
        }

        HandleNoTarget();
    }

    internal void ProcessPointerPress(TopLevel root, Point position)
    {
        if (_isDisposed)
        {
            return;
        }

        if (_isInteractive && _popup.IsOpen && ReferenceEquals(root, _currentAnchorRoot) && CurrentVisualBounds.Contains(position))
        {
            return;
        }

        DismissImmediately();
    }

    internal void ProcessPointerWheel()
    {
        if (_isDisposed)
        {
            return;
        }

        DismissImmediately();
    }

    internal void ProcessOwnPopupPointerMove()
    {
        if (_isDisposed || !_isInteractive || !_popup.IsOpen)
        {
            return;
        }

        _isPointerOverPopup = true;
        _hasExitPoint = false;
        CancelDeadline();

        if (_state == MorphingToolTipState.WarmGrace)
        {
            _state = MorphingToolTipState.Open;
        }
        else if (_state == MorphingToolTipState.Closing)
        {
            StartFadeToOpen(isColdOpen: false);
            _state = MorphingToolTipState.Open;
            ScheduleAnimationFrame();
        }
    }

    internal void ProcessOwnPopupPointerLeave()
    {
        if (_isDisposed || !_isInteractive)
        {
            return;
        }

        _isPointerOverPopup = false;
        if (_state is MorphingToolTipState.Opening or MorphingToolTipState.Open)
        {
            EnterWarmGrace(GetGraceDelayMs(_activeTarget));
        }
    }

    internal void AdvanceFrame()
    {
        if (_isDisposed)
        {
            return;
        }

        var now = _monotonicClock();
        EvaluateStateTimers(now);
        StepAnimation(now);
    }

    internal void DismissImmediately()
    {
        CancelDeadline();
        StopAllAnimations();
        DetachTrackedTarget();

        _pendingTarget = null;
        _pendingRoot = null;
        _pendingContent = null;
        _activeTarget = null;
        _currentContent = null;
        _isInteractive = false;
        _isPointerOverPopup = false;
        _hasExitPoint = false;
        _state = MorphingToolTipState.Closed;

        _outgoingPresenter.IsVisible = false;
        _outgoingPresenter.Content = null;
        MorphContentPanel.SetLockedArrangeSize(_outgoingPresenter, null);
        _currentPresenter.Content = null;
        MorphContentPanel.SetLockedArrangeSize(_currentPresenter, null);
        _currentContentInnerSize = default;

        ApplyHitTestMode(interactive: false);

        if (_popup.IsOpen)
        {
            _popup.IsOpen = false;
        }

        _currentAnchorRoot = _isDisposed ? null : _ownerWindow;
        _popup.PlacementTarget = _isDisposed ? null : _ownerWindow;
        _envelopeSize = default;
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        _stateTimer.Tick -= OnStateTimerTick;
        _popup.Opened -= OnPopupOpened;
        _ownerWindow.Deactivated -= OnOwnerWindowDeactivated;
        _ownerWindow.PositionChanged -= OnOwnerWindowPositionChanged;
        _subscriptions.Dispose();

        DismissImmediately();
        _popupHostPanel.Children.Remove(_popup);
    }

    private void OnInputProcess(RawInputEventArgs e)
    {
        if (_isDisposed || e is not RawPointerEventArgs pointerArgs)
        {
            return;
        }

        var root = AvaloniaInternals.TryGetTopLevel(pointerArgs.Root);
        if (root is null)
        {
            return;
        }

        if (AvaloniaInternals.GetPopupHost(_popup) is PopupRoot ownPopupRoot && ReferenceEquals(root, ownPopupRoot))
        {
            HandleOwnPopupRawPointer(pointerArgs);
            return;
        }

        if (!AvaloniaInternals.IsOwnedByTopLevel(root, _ownerWindow))
        {
            return;
        }

        switch (pointerArgs.Type)
        {
            case RawPointerEventType.Move:
                ProcessPointerMove(root, pointerArgs.Position, pointerArgs.InputModifiers);
                break;
            case RawPointerEventType.LeaveWindow:
                ProcessPointerLeave(root, pointerArgs.Position);
                break;
            case RawPointerEventType.Wheel:
                ProcessPointerWheel();
                break;
            case RawPointerEventType.LeftButtonDown:
            case RawPointerEventType.RightButtonDown:
            case RawPointerEventType.MiddleButtonDown:
                ProcessPointerPress(root, pointerArgs.Position);
                break;
        }
    }

    private void HandleOwnPopupRawPointer(RawPointerEventArgs args)
    {
        switch (args.Type)
        {
            case RawPointerEventType.Move:
                if (_isInteractive)
                {
                    ProcessOwnPopupPointerMove();
                }

                break;
            case RawPointerEventType.LeaveWindow:
                if (_isInteractive)
                {
                    ProcessOwnPopupPointerLeave();
                }

                break;
            case RawPointerEventType.Wheel:
                if (!_isInteractive)
                {
                    DismissImmediately();
                }

                break;
            case RawPointerEventType.LeftButtonDown:
            case RawPointerEventType.RightButtonDown:
            case RawPointerEventType.MiddleButtonDown:
                if (!_isInteractive)
                {
                    DismissImmediately();
                }

                break;
        }
    }

    private void HandleNoTarget()
    {
        if (_state == MorphingToolTipState.PendingOpen)
        {
            CancelDeadline();
            DetachTrackedTarget();
            _pendingTarget = null;
            _pendingRoot = null;
            _pendingContent = null;
            _state = MorphingToolTipState.Closed;
            return;
        }

        if (_state is MorphingToolTipState.Opening or MorphingToolTipState.Open)
        {
            EnterWarmGrace(GetGraceDelayMs(_activeTarget));
        }
    }

    private void HandleResolvedTarget(TopLevel root, Control target, object content, bool isInteractive, Point pointerPos)
    {
        if (ReferenceEquals(target, _activeTarget) && Equals(content, _currentContent))
        {
            CancelDeadline();
            _hasExitPoint = false;
            if (_state == MorphingToolTipState.WarmGrace)
            {
                _state = MorphingToolTipState.Open;
            }
            else if (_state == MorphingToolTipState.Closing)
            {
                StartFadeToOpen(isColdOpen: false);
                _state = MorphingToolTipState.Open;
                ScheduleAnimationFrame();
            }

            return;
        }

        if (_state is MorphingToolTipState.Closed or MorphingToolTipState.PendingOpen)
        {
            if (ReferenceEquals(target, _pendingTarget) && Equals(content, _pendingContent) && _state == MorphingToolTipState.PendingOpen)
            {
                _pendingPointerPos = pointerPos;
                return;
            }

            _pendingTarget = target;
            _pendingRoot = root;
            _pendingContent = content;
            _pendingPointerPos = pointerPos;
            _state = MorphingToolTipState.PendingOpen;
            AttachTrackedTarget(target);

            var showDelay = ToolTip.GetShowDelay(target);
            if (showDelay <= 0)
            {
                CancelDeadline();
                OpenCold(root, target, content, isInteractive, pointerPos);
            }
            else
            {
                ScheduleDeadline(_monotonicClock() + TimeSpan.FromMilliseconds(showDelay));
            }

            return;
        }

        // Opening, Open, WarmGrace, or Closing -> warm switch!
        CancelDeadline();
        _hasExitPoint = false;
        _isPointerOverPopup = false;

        if (!ReferenceEquals(root, _currentAnchorRoot))
        {
            DismissImmediately();
            OpenCold(root, target, content, isInteractive, pointerPos);
            return;
        }

        PerformWarmSwitch(root, target, content, isInteractive, pointerPos);
    }

    private void OpenCold(TopLevel root, Control target, object content, bool isInteractive, Point pointerPos)
    {
        _pendingTarget = null;
        _pendingRoot = null;
        _pendingContent = null;

        AttachTrackedTarget(target);
        _activeTarget = target;
        _currentContent = content;
        _isInteractive = isInteractive;
        _currentAnchorRoot = root;
        _lastPointerPos = pointerPos;
        _hasExitPoint = false;
        _isPointerOverPopup = false;

        ApplyHitTestMode(isInteractive);

        _outgoingPresenter.IsVisible = false;
        _outgoingPresenter.Content = null;
        MorphContentPanel.SetLockedArrangeSize(_outgoingPresenter, null);
        _shadowHost.Opacity = 0.0;

        _popup.PlacementTarget = root;
        if (!_popup.IsOpen)
        {
            _popup.IsOpen = true;
        }

        var maxWidth = ResolveMaxWidth(target);
        var (cardSize, innerSize) = MeasureCardSize(content, maxWidth);
        var placement = ComputePlacement(root, target, pointerPos, cardSize);

        _currentEdge = placement.Edge;
        _currentVisualTopLeft = placement.VisualTopLeft;
        _currentCardSize = cardSize;
        _currentContentInnerSize = innerSize;

        ResizeEnvelopeOnce(cardSize);
        _shadowHost.Width = cardSize.Width;
        _shadowHost.Height = cardSize.Height;
        MorphContentPanel.SetLockedArrangeSize(_currentPresenter, null);
        ApplyPopupVisualTopLeft(placement.VisualTopLeft);

        StartFadeToOpen(isColdOpen: true);
        _isAnimatingGeometry = false;
        _isAnimatingCrossFade = false;
        _state = MorphingToolTipState.Opening;
        _hasActiveAnimation = true;
        ScheduleAnimationFrame();
    }

    private void PerformWarmSwitch(TopLevel root, Control target, object content, bool isInteractive, Point pointerPos)
    {
        var oldContent = _currentContent;
        var oldVisualTopLeft = _currentVisualTopLeft;
        var oldCardSize = _currentCardSize;
        var oldContentInnerSize = _currentContentInnerSize;
        var contentChanged = !Equals(oldContent, content);

        AttachTrackedTarget(target);
        _activeTarget = target;
        _currentContent = content;
        _isInteractive = isInteractive;
        _lastPointerPos = pointerPos;

        ApplyHitTestMode(isInteractive);

        var maxWidth = ResolveMaxWidth(target);
        var (targetCardSize, targetInnerSize) = MeasureCardSize(content, maxWidth);
        _currentContentInnerSize = targetInnerSize;
        var placement = ComputePlacement(root, target, pointerPos, targetCardSize);
        _currentEdge = placement.Edge;

        var now = _monotonicClock();
        var shouldGlide = MorphingToolTipGeometry.ShouldGlide(oldVisualTopLeft, placement.VisualTopLeft);
        if (shouldGlide)
        {
            // Grow envelope once up front if target expands in either axis so neither old nor new card clips.
            var targetEnvelope = ToEnvelopeSize(targetCardSize);
            var neededEnvelopeW = Math.Max(_envelopeSize.Width, targetEnvelope.Width);
            var neededEnvelopeH = Math.Max(_envelopeSize.Height, targetEnvelope.Height);
            if (neededEnvelopeW > _envelopeSize.Width + SizeEpsilon || neededEnvelopeH > _envelopeSize.Height + SizeEpsilon)
            {
                SetEnvelopeSize(new Size(neededEnvelopeW, neededEnvelopeH));
            }

            // Cross-fade non-Visual outgoing content only; never re-parent an active Visual.
            if (contentChanged && oldContent is not null && oldContent is not Visual)
            {
                MorphContentPanel.SetLockedArrangeSize(_outgoingPresenter, oldContentInnerSize);
                _outgoingPresenter.Content = oldContent;
                FlushStylingAndTemplates(_outgoingPresenter);
                _outgoingPresenter.Opacity = 1.0;
                _outgoingPresenter.IsVisible = true;
                _currentPresenter.Opacity = 0.0;
                _isAnimatingCrossFade = true;
                _crossFadeStart = now;
            }
            else
            {
                _outgoingPresenter.IsVisible = false;
                _outgoingPresenter.Content = null;
                MorphContentPanel.SetLockedArrangeSize(_outgoingPresenter, null);
                _currentPresenter.Opacity = 1.0;
                _isAnimatingCrossFade = false;
            }

            _fromVisualTopLeft = oldVisualTopLeft;
            _toVisualTopLeft = placement.VisualTopLeft;
            _fromCardSize = oldCardSize;
            _toCardSize = targetCardSize;
            _geometryAnimStart = now;
            _geometryAnimDurationMs = MorphingToolTipGeometry.ComputeGlideDurationMs(oldVisualTopLeft, placement.VisualTopLeft);
            _isAnimatingGeometry = true;

            // Lock incoming presenter to its exact natural layout size so it never reflows during morph.
            MorphContentPanel.SetLockedArrangeSize(_currentPresenter, targetInnerSize);
            StartFadeToOpen(isColdOpen: false);
            _state = MorphingToolTipState.Open;
        }
        else
        {
            // Far jump: snap position & size cleanly and resize envelope once, playing a crisp pop-in.
            _outgoingPresenter.IsVisible = false;
            _outgoingPresenter.Content = null;
            MorphContentPanel.SetLockedArrangeSize(_outgoingPresenter, null);
            _isAnimatingCrossFade = false;
            _isAnimatingGeometry = false;

            _currentVisualTopLeft = placement.VisualTopLeft;
            _currentCardSize = targetCardSize;
            _shadowHost.Width = targetCardSize.Width;
            _shadowHost.Height = targetCardSize.Height;
            MorphContentPanel.SetLockedArrangeSize(_currentPresenter, null);
            ApplyPopupVisualTopLeft(placement.VisualTopLeft);
            ResizeEnvelopeOnce(targetCardSize);

            _shadowHost.Opacity = 0.0;
            StartFadeToOpen(isColdOpen: true);
            _state = MorphingToolTipState.Opening;
        }

        _hasActiveAnimation = _isAnimatingGeometry || _isAnimatingFade || _isAnimatingCrossFade;
        ScheduleAnimationFrame();
    }

    private void EnterWarmGrace(double delayMs)
    {
        if (delayMs <= 0)
        {
            BeginClosing();
            return;
        }

        _state = MorphingToolTipState.WarmGrace;
        ScheduleDeadline(_monotonicClock() + TimeSpan.FromMilliseconds(delayMs));
    }

    private void BeginClosing()
    {
        CancelDeadline();
        var now = _monotonicClock();
        _fadeAnimStart = now;
        _fadeAnimDurationMs = CloseAnimationDurationMs;
        _fromOpacity = _shadowHost.Opacity;
        _toOpacity = 0.0;
        _fromScale = _cardScale.ScaleX;
        _toScale = CloseScaleTo;
        _fromMicroOffset = new Point(_cardMicroOffset.X, _cardMicroOffset.Y);
        _toMicroOffset = default;
        _isAnimatingFade = true;
        _isAnimatingCrossFade = false;
        _outgoingPresenter.Opacity = 0.0;
        _outgoingPresenter.IsVisible = false;
        _outgoingPresenter.Content = null;
        MorphContentPanel.SetLockedArrangeSize(_outgoingPresenter, null);
        _currentPresenter.Opacity = 1.0;
        _state = MorphingToolTipState.Closing;
        _hasActiveAnimation = true;
        ScheduleAnimationFrame();
    }

    private void StartFadeToOpen(bool isColdOpen)
    {
        var now = _monotonicClock();
        _fadeAnimStart = now;
        _fadeAnimDurationMs = OpenAnimationDurationMs;
        _fromOpacity = isColdOpen ? 0.0 : _shadowHost.Opacity;
        _toOpacity = 1.0;
        _fromScale = isColdOpen ? OpenScaleFrom : _cardScale.ScaleX;
        _toScale = 1.0;
        _fromMicroOffset = isColdOpen ? GetMicroSlideOffset(_currentEdge) : new Point(_cardMicroOffset.X, _cardMicroOffset.Y);
        _toMicroOffset = default;
        _isAnimatingFade = true;
    }

    private void EvaluateStateTimers(TimeSpan now)
    {
        if (!_hasScheduledDeadline || now < _scheduledDeadline)
        {
            return;
        }

        CancelDeadline();

        if (_state == MorphingToolTipState.PendingOpen)
        {
            if (_pendingTarget is { } target
                && _pendingRoot is { } root
                && target.IsAttachedToVisualTree()
                && UnwrapTip(ToolTip.GetTip(target)) is { } liveTip)
            {
                OpenCold(root, target, liveTip, ToolTipAssist.GetIsInteractive(target), _pendingPointerPos);
            }
            else
            {
                DetachTrackedTarget();
                _pendingTarget = null;
                _pendingRoot = null;
                _pendingContent = null;
                _state = MorphingToolTipState.Closed;
            }
        }
        else if (_state == MorphingToolTipState.WarmGrace)
        {
            if (!_isPointerOverPopup)
            {
                BeginClosing();
            }
        }
    }

    private void OnStateTimerTick(object? sender, EventArgs e)
    {
        var now = _monotonicClock();
        if (_hasScheduledDeadline && now < _scheduledDeadline)
        {
            ScheduleDeadline(_scheduledDeadline);
            return;
        }

        EvaluateStateTimers(now);
    }

    private void OnAnimationFrame()
    {
        _rafPending = false;
        if (_isDisposed)
        {
            return;
        }

        var now = _monotonicClock();
        EvaluateStateTimers(now);
        StepAnimation(now);

        if (_hasActiveAnimation)
        {
            ScheduleAnimationFrame();
        }
    }

    private void StepAnimation(TimeSpan now)
    {
        if (!_hasActiveAnimation)
        {
            return;
        }

        if (_isAnimatingGeometry)
        {
            var rawT = _geometryAnimDurationMs <= 0.0 ? 1.0 : (now - _geometryAnimStart).TotalMilliseconds / _geometryAnimDurationMs;
            var t = MorphingToolTipGeometry.EaseOutCubic(rawT);

            var x = _fromVisualTopLeft.X + (_toVisualTopLeft.X - _fromVisualTopLeft.X) * t;
            var y = _fromVisualTopLeft.Y + (_toVisualTopLeft.Y - _fromVisualTopLeft.Y) * t;
            var w = _fromCardSize.Width + (_toCardSize.Width - _fromCardSize.Width) * t;
            var h = _fromCardSize.Height + (_toCardSize.Height - _fromCardSize.Height) * t;

            _currentVisualTopLeft = new Point(x, y);
            _currentCardSize = new Size(w, h);
            _shadowHost.Width = w;
            _shadowHost.Height = h;
            ApplyPopupVisualTopLeft(_currentVisualTopLeft);

            if (rawT >= 1.0)
            {
                _isAnimatingGeometry = false;
                _currentVisualTopLeft = _toVisualTopLeft;
                _currentCardSize = _toCardSize;
                _shadowHost.Width = _toCardSize.Width;
                _shadowHost.Height = _toCardSize.Height;
                MorphContentPanel.SetLockedArrangeSize(_currentPresenter, null);
                ApplyPopupVisualTopLeft(_toVisualTopLeft);
                ResizeEnvelopeOnce(_toCardSize);
            }
        }

        if (_isAnimatingFade)
        {
            var rawT = _fadeAnimDurationMs <= 0.0 ? 1.0 : (now - _fadeAnimStart).TotalMilliseconds / _fadeAnimDurationMs;
            var t = MorphingToolTipGeometry.EaseOutCubic(rawT);

            _shadowHost.Opacity = _fromOpacity + (_toOpacity - _fromOpacity) * t;
            var scale = _fromScale + (_toScale - _fromScale) * t;
            _cardScale.ScaleX = scale;
            _cardScale.ScaleY = scale;
            _cardMicroOffset.X = _fromMicroOffset.X + (_toMicroOffset.X - _fromMicroOffset.X) * t;
            _cardMicroOffset.Y = _fromMicroOffset.Y + (_toMicroOffset.Y - _fromMicroOffset.Y) * t;

            if (rawT >= 1.0)
            {
                _isAnimatingFade = false;
                _shadowHost.Opacity = _toOpacity;
                _cardScale.ScaleX = _toScale;
                _cardScale.ScaleY = _toScale;
                _cardMicroOffset.X = _toMicroOffset.X;
                _cardMicroOffset.Y = _toMicroOffset.Y;

                if (_state == MorphingToolTipState.Opening)
                {
                    _state = MorphingToolTipState.Open;
                }
                else if (_state == MorphingToolTipState.Closing)
                {
                    DismissImmediately();
                    return;
                }
            }
        }

        if (_isAnimatingCrossFade)
        {
            var rawT = (now - _crossFadeStart).TotalMilliseconds / CrossFadeDurationMs;
            var t = MorphingToolTipGeometry.EaseOutCubic(rawT);
            _outgoingPresenter.Opacity = 1.0 - t;
            _currentPresenter.Opacity = t;

            if (rawT >= 1.0)
            {
                _isAnimatingCrossFade = false;
                _outgoingPresenter.Opacity = 0.0;
                _outgoingPresenter.IsVisible = false;
                _outgoingPresenter.Content = null;
                MorphContentPanel.SetLockedArrangeSize(_outgoingPresenter, null);
                _currentPresenter.Opacity = 1.0;
            }
        }

        _hasActiveAnimation = _isAnimatingGeometry || _isAnimatingFade || _isAnimatingCrossFade;
    }

    private void ScheduleAnimationFrame()
    {
        if (_rafPending || !_hasActiveAnimation || _isDisposed)
        {
            return;
        }

        _rafPending = true;
        (_currentAnchorRoot ?? _ownerWindow).RequestAnimationFrame(_ => OnAnimationFrame());
    }

    private void ScheduleDeadline(TimeSpan deadline)
    {
        _hasScheduledDeadline = true;
        _scheduledDeadline = deadline;

        _stateTimer.Stop();
        var remaining = deadline - _monotonicClock();
        _stateTimer.Interval = remaining <= TimeSpan.Zero ? TimeSpan.FromMilliseconds(1) : remaining;
        _stateTimer.Start();
    }

    private void CancelDeadline()
    {
        _hasScheduledDeadline = false;
        _stateTimer.Stop();
    }

    private void StopAllAnimations()
    {
        _hasActiveAnimation = false;
        _isAnimatingGeometry = false;
        _isAnimatingFade = false;
        _isAnimatingCrossFade = false;
        _cardScale.ScaleX = 1.0;
        _cardScale.ScaleY = 1.0;
        _cardMicroOffset.X = 0.0;
        _cardMicroOffset.Y = 0.0;
        _currentPresenter.Opacity = 1.0;
        _outgoingPresenter.Opacity = 0.0;
    }

    private void ApplyHitTestMode(bool interactive)
    {
        _popup.IsHitTestVisible = interactive;
        _shadowHost.IsHitTestVisible = interactive;
        _chromeBorder.IsHitTestVisible = interactive;
        _envelopeRoot.IsHitTestVisible = false;
    }

    private void ApplyPopupVisualTopLeft(Point visualTopLeft)
    {
        _popup.HorizontalOffset = visualTopLeft.X - ShadowMargin.Left;
        _popup.VerticalOffset = visualTopLeft.Y - ShadowMargin.Top;
    }

    private void ResizeEnvelopeOnce(Size cardSize)
    {
        var targetEnvelope = ToEnvelopeSize(cardSize);
        if (Math.Abs(_envelopeSize.Width - targetEnvelope.Width) > SizeEpsilon
            || Math.Abs(_envelopeSize.Height - targetEnvelope.Height) > SizeEpsilon)
        {
            SetEnvelopeSize(targetEnvelope);
        }
    }

    private void SetEnvelopeSize(Size envelopeSize)
    {
        _envelopeSize = envelopeSize;
        _envelopeRoot.Width = envelopeSize.Width;
        _envelopeRoot.Height = envelopeSize.Height;
        PopupResizeCount++;
    }

    private static Size ToEnvelopeSize(Size cardSize)
    {
        return new Size(
            cardSize.Width + ShadowMargin.Left + ShadowMargin.Right,
            cardSize.Height + ShadowMargin.Top + ShadowMargin.Bottom);
    }

    private (Size CardSize, Size InnerSize) MeasureCardSize(object content, double maxWidth)
    {
        var scaling = (_currentAnchorRoot ?? _ownerWindow).RenderScaling;
        if (!double.IsFinite(scaling) || scaling <= 0.0)
        {
            scaling = 1.0;
        }

        _chromeBorder.ApplyStyling();
        var roundedBorder = LayoutHelper.RoundLayoutThickness(_chromeBorder.BorderThickness, scaling);
        var borderH = roundedBorder.Left + roundedBorder.Right;
        var borderV = roundedBorder.Top + roundedBorder.Bottom;

        MorphContentPanel.SetLockedArrangeSize(_currentPresenter, null);
        _currentPresenter.Content = content;
        FlushStylingAndTemplates(_currentPresenter);
        _currentPresenter.InvalidateMeasure();

        var maxInnerW = Math.Max(16.0, maxWidth - borderH);
        var maxInnerH = Math.Max(16.0, MaxCardHeight - borderV);
        _currentPresenter.Measure(new Size(maxInnerW, maxInnerH));

        var roundedDesired = LayoutHelper.RoundLayoutSizeUp(_currentPresenter.DesiredSize, scaling);
        // Add a 1 DIP horizontal cushion so sub-pixel TextLayout float drift cannot trigger a stray last-char wrap.
        var innerWidth = Math.Min(maxInnerW, roundedDesired.Width + 1.0);
        var innerHeight = Math.Min(maxInnerH, roundedDesired.Height);
        var cardWidth = Math.Clamp(LayoutHelper.RoundLayoutValueUp(innerWidth + borderH, scaling), MinCardWidth, maxWidth);
        var cardHeight = Math.Clamp(LayoutHelper.RoundLayoutValueUp(innerHeight + borderV, scaling), MinCardHeight, MaxCardHeight);
        var finalInner = new Size(Math.Max(0.0, cardWidth - borderH), Math.Max(0.0, cardHeight - borderV));
        return (new Size(cardWidth, cardHeight), finalInner);
    }

    private static void FlushStylingAndTemplates(Visual root)
    {
        var visited = new HashSet<Visual>(ReferenceEqualityComparer.Instance);
        var queue = new Queue<Visual>();
        if (visited.Add(root))
        {
            queue.Enqueue(root);
        }

        while (queue.Count > 0)
        {
            var visual = queue.Dequeue();
            if (visual is StyledElement styled)
            {
                styled.ApplyStyling();
            }

            if (visual is TemplatedControl templated)
            {
                templated.ApplyTemplate();
            }

            if (visual is ContentPresenter presenter)
            {
                presenter.UpdateChild();
            }

            foreach (var child in visual.GetVisualChildren())
            {
                if (visited.Add(child))
                {
                    queue.Enqueue(child);
                }
            }
        }
    }

    private MorphingToolTipPlacementResult ComputePlacement(TopLevel root, Control target, Point pointerPos, Size cardSize)
    {
        var anchorRect = GetAnchorRectInRoot(target, root);
        var workArea = GetWorkAreaInRoot(root, pointerPos);
        var explicitPlacement = target.IsSet(ToolTip.PlacementProperty)
            ? ToolTip.GetPlacement(target)
            : (PlacementMode?)null;
        var horizontalOffset = target.IsSet(ToolTip.HorizontalOffsetProperty)
            ? ToolTip.GetHorizontalOffset(target)
            : 0.0;
        var verticalOffset = target.IsSet(ToolTip.VerticalOffsetProperty) || explicitPlacement == PlacementMode.Pointer
            ? ToolTip.GetVerticalOffset(target)
            : 0.0;

        return MorphingToolTipGeometry.ComputeTargetPlacement(
            anchorRect,
            pointerPos,
            cardSize,
            explicitPlacement,
            horizontalOffset,
            verticalOffset,
            workArea);
    }

    private static Rect GetAnchorRectInRoot(Control target, TopLevel root)
    {
        var topLeft = target.TranslatePoint(default, root);
        if (topLeft is not { } origin)
        {
            return new Rect(default, target.Bounds.Size);
        }

        return new Rect(origin, target.Bounds.Size);
    }

    private Rect GetWorkAreaInRoot(TopLevel anchorRoot, Point samplePointInRoot)
    {
        if (AvaloniaInternals.TryPointToScreen(anchorRoot, samplePointInRoot, out var screenPoint)
            && _ownerWindow.Screens.ScreenFromPoint(screenPoint) is { WorkingArea: { Width: > 0, Height: > 0 } workingArea }
            && AvaloniaInternals.TryPointToClient(anchorRoot, workingArea.TopLeft, out var clientTopLeft)
            && AvaloniaInternals.TryPointToClient(anchorRoot, workingArea.BottomRight, out var clientBottomRight))
        {
            return new Rect(clientTopLeft, clientBottomRight);
        }

        return new Rect(
            0,
            0,
            Math.Max(1.0, anchorRoot.ClientSize.Width),
            Math.Max(1.0, anchorRoot.ClientSize.Height));
    }

    private (Control Target, object Content, bool IsInteractive)? ResolveTargetAt(TopLevel root, Point position)
    {
        foreach (var visual in root.GetVisualsAt(position))
        {
            if (ReferenceEquals(visual, _envelopeRoot) || _envelopeRoot.IsVisualAncestorOf(visual))
            {
                continue;
            }

            foreach (var ancestor in visual.GetSelfAndVisualAncestors())
            {
                if (ancestor is not Control control)
                {
                    continue;
                }

                if (control is TextBlock textBlock && ToolTipAssist.GetShowWhenTrimmed(textBlock))
                {
                    ToolTipAssist.UpdateTrimmedToolTip(textBlock);
                }

                if (!control.IsEffectivelyEnabled && !ToolTip.GetShowOnDisabled(control))
                {
                    continue;
                }

                var unwrapped = UnwrapTip(ToolTip.GetTip(control));
                if (unwrapped is null)
                {
                    continue;
                }

                return (control, unwrapped, ToolTipAssist.GetIsInteractive(control));
            }
        }

        return null;
    }

    private static object? UnwrapTip(object? rawTip)
    {
        var value = rawTip is ToolTip toolTip ? toolTip.Content : rawTip;
        if (value is string { Length: 0 })
        {
            return null;
        }

        return value;
    }

    private static double ResolveMaxWidth(Control target)
    {
        var maxWidth = ToolTipAssist.GetMaxWidth(target);
        if (double.IsFinite(maxWidth) && maxWidth > 0.0)
        {
            return Math.Max(MinCardWidth, maxWidth);
        }

        return DefaultMaxWidth;
    }

    private static double GetGraceDelayMs(Control? target)
    {
        if (target is null)
        {
            return DefaultWarmGraceMs;
        }

        if (ToolTipAssist.GetIsInteractive(target))
        {
            return Math.Max(0, ToolTipAssist.GetInteractiveCloseDelay(target));
        }

        return target.IsSet(ToolTip.BetweenShowDelayProperty)
            ? Math.Max(0, ToolTip.GetBetweenShowDelay(target))
            : DefaultWarmGraceMs;
    }

    private static Point GetMicroSlideOffset(MorphingToolTipEdge edge)
    {
        return edge switch
        {
            MorphingToolTipEdge.Bottom => new Point(0, -MicroSlideDistance),
            MorphingToolTipEdge.Top => new Point(0, MicroSlideDistance),
            MorphingToolTipEdge.Right => new Point(-MicroSlideDistance, 0),
            MorphingToolTipEdge.Left => new Point(MicroSlideDistance, 0),
            _ => default,
        };
    }

    private void AttachTrackedTarget(Control target)
    {
        if (ReferenceEquals(_trackedTarget, target))
        {
            return;
        }

        DetachTrackedTarget();
        _trackedTarget = target;
        target.PropertyChanged += OnTrackedTargetPropertyChanged;
        target.DetachedFromVisualTree += OnTrackedTargetDetached;
    }

    private void DetachTrackedTarget()
    {
        if (_trackedTarget is null)
        {
            return;
        }

        _trackedTarget.PropertyChanged -= OnTrackedTargetPropertyChanged;
        _trackedTarget.DetachedFromVisualTree -= OnTrackedTargetDetached;
        _trackedTarget = null;
    }

    private void OnTrackedTargetPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (sender is not Control target || !ReferenceEquals(target, _trackedTarget))
        {
            return;
        }

        if (e.Property == ToolTip.IsOpenProperty && e.NewValue is false)
        {
            DismissImmediately();
            return;
        }

        if (e.Property != ToolTip.TipProperty)
        {
            return;
        }

        var updated = UnwrapTip(e.NewValue);
        if (updated is null)
        {
            if (_state == MorphingToolTipState.PendingOpen)
            {
                DismissImmediately();
            }
            else if (_state is MorphingToolTipState.Opening or MorphingToolTipState.Open)
            {
                EnterWarmGrace(GetGraceDelayMs(target));
            }

            return;
        }

        if (_state == MorphingToolTipState.PendingOpen)
        {
            _pendingContent = updated;
            return;
        }

        if (_state is MorphingToolTipState.Opening or MorphingToolTipState.Open
            && !Equals(updated, _currentContent)
            && _currentAnchorRoot is { } root)
        {
            PerformWarmSwitch(root, target, updated, ToolTipAssist.GetIsInteractive(target), _lastPointerPos);
        }
    }

    private void OnTrackedTargetDetached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        DismissImmediately();
    }

    private void OnPopupOpened(object? sender, EventArgs e)
    {
        if (_realClock is not null && AvaloniaInternals.GetPopupHost(_popup) is PopupRoot popupRoot)
        {
            AvaloniaInternals.SetAnimatableClock(popupRoot, _realClock);
        }
    }

    private void OnOwnerWindowDeactivated(object? sender, EventArgs e)
    {
        DismissImmediately();
    }

    private void OnOwnerWindowPositionChanged(object? sender, PixelPointEventArgs e)
    {
        DismissImmediately();
    }

    private sealed class MorphContentPanel : Panel
    {
        public static readonly AttachedProperty<Size?> LockedArrangeSizeProperty =
            AvaloniaProperty.RegisterAttached<Control, Size?>("LockedArrangeSize", typeof(MorphContentPanel));

        static MorphContentPanel()
        {
            LockedArrangeSizeProperty.Changed.AddClassHandler<Control>(OnLockedArrangeSizeChanged);
        }

        public static Size? GetLockedArrangeSize(Control control) => control.GetValue(LockedArrangeSizeProperty);

        public static void SetLockedArrangeSize(Control control, Size? value) => control.SetValue(LockedArrangeSizeProperty, value);

        protected override Size MeasureOverride(Size availableSize)
        {
            var maxWidth = 0.0;
            var maxHeight = 0.0;

            foreach (var child in Children)
            {
                if (!child.IsVisible)
                {
                    continue;
                }

                var measureSize = GetLockedArrangeSize(child) ?? availableSize;
                child.Measure(measureSize);
                maxWidth = Math.Max(maxWidth, child.DesiredSize.Width);
                maxHeight = Math.Max(maxHeight, child.DesiredSize.Height);
            }

            return new Size(maxWidth, maxHeight);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            foreach (var child in Children)
            {
                if (!child.IsVisible)
                {
                    continue;
                }

                var targetSize = GetLockedArrangeSize(child)
                    ?? new Size(
                        Math.Max(finalSize.Width, child.DesiredSize.Width),
                        Math.Max(finalSize.Height, child.DesiredSize.Height));
                child.Arrange(new Rect(default, targetSize));
            }

            return finalSize;
        }

        private static void OnLockedArrangeSizeChanged(Control control, AvaloniaPropertyChangedEventArgs e)
        {
            if (control.GetVisualParent() is MorphContentPanel parent)
            {
                parent.InvalidateMeasure();
                parent.InvalidateArrange();
            }
        }
    }
}
