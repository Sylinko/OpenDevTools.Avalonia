using Avalonia.Controls.Primitives;
using Avalonia.Input.Raw;
using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Internals;
using OpenDevTools.Avalonia.Services.SourceMapping;

namespace OpenDevTools.Avalonia.Services;

internal sealed class ElementPickerService : ObservableObject, IDisposable
{
    private readonly DevToolsRootRegistry _rootRegistry;
    private readonly ControllableClockService _clockService;
    private readonly PopupFreezeService _popupFreezeService;
    private readonly ISourceLocator _sourceLocator;
    private readonly HotKeyConfiguration _hotKeys;
    private readonly CompositeDisposable _subscriptions = new();
    private readonly HashSet<PopupRoot> _watchedPopupRoots = [];

    private IReadOnlyList<Visual> _currentHitStack = [];
    private int _hitDepthIndex;
    private TopLevel? _lastHostTopLevel;
    private Point _lastHostClientPoint;
    private PixelPoint? _lastHostScreenPoint;
    private BoxModelAdorner? _hoverAdorner;
    private bool _includeHitTestInvisible;
    private bool _pendingModifierOnlyInspect;
    private bool _shouldSuppressNextLeftButtonUp;
    private bool _shouldSuppressNextRightButtonUp;
    private bool _shouldSuppressNextAltKeyUp;
    private bool _isDisposed;

    public ElementPickerService(
        DevToolsRootRegistry rootRegistry,
        ControllableClockService clockService,
        PopupFreezeService popupFreezeService,
        ISourceLocator sourceLocator,
        HotKeyConfiguration hotKeys)
    {
        _rootRegistry = rootRegistry ?? throw new ArgumentNullException(nameof(rootRegistry));
        _clockService = clockService ?? throw new ArgumentNullException(nameof(clockService));
        _popupFreezeService = popupFreezeService ?? throw new ArgumentNullException(nameof(popupFreezeService));
        _sourceLocator = sourceLocator ?? throw new ArgumentNullException(nameof(sourceLocator));
        _hotKeys = hotKeys ?? throw new ArgumentNullException(nameof(hotKeys));

        if (AvaloniaInternals.GetInputManager() is { } inputManager)
        {
            _subscriptions.Add(inputManager.PreProcess.Subscribe(OnInputPreProcess));
            _subscriptions.Add(inputManager.Process.Subscribe(OnInputProcess));
        }

        if (AvaloniaInternals.GetKeyboardDevice() is { } keyboard)
        {
            keyboard.PropertyChanged += OnKeyboardPropertyChanged;
            _subscriptions.Add(Disposable.Create(() => keyboard.PropertyChanged -= OnKeyboardPropertyChanged));
            UpdateFocusedElement();
        }

        _rootRegistry.RootsChanged += OnRootsChanged;
        _subscriptions.Add(Disposable.Create(() => _rootRegistry.RootsChanged -= OnRootsChanged));
    }

    public bool IsHotKeysActive
    {
        get;
        set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            if (!value)
            {
                _pendingModifierOnlyInspect = false;
                if (!IsPicking)
                {
                    _lastHostTopLevel = null;
                    _lastHostScreenPoint = null;
                    PointerOverRoot = null;
                    PointerOverElement = null;
                }
            }
        }
    }

    public bool IsPicking
    {
        get;
        set
        {
            if (!SetProperty(ref field, value))
            {
                return;
            }

            if (!value)
            {
                ClearHover();
            }

            _includeHitTestInvisible = false;
            _pendingModifierOnlyInspect = false;
            _shouldSuppressNextLeftButtonUp = false;
            _shouldSuppressNextRightButtonUp = false;
        }
    }

    internal bool IncludeHitTestInvisible => _includeHitTestInvisible;

    public Visual? HoveredVisual
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public Visual? SelectedVisual
    {
        get;
        set => SetProperty(ref field, value);
    }

    public IInputRoot? PointerOverRoot
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public IInputElement? PointerOverElement
    {
        get;
        private set
        {
            if (SetProperty(ref field, value))
            {
                RaisePropertyChanged(nameof(PointerOverElementName));
            }
        }
    }

    public string PointerOverElementName => PointerOverElement?.GetType().Name ?? "(none)";

    public IInputElement? FocusedElement
    {
        get;
        private set
        {
            if (SetProperty(ref field, value))
            {
                RaisePropertyChanged(nameof(FocusedElementName));
            }
        }
    }

    public string FocusedElementName => FocusedElement?.GetType().Name ?? "(none)";

    public event Action<Visual>? VisualSelected;

    public event Action<bool>? ValueFramesFreezeRequested;

    public event Action? ScreenshotRequested;

    public void TogglePickMode()
    {
        IsPicking = !IsPicking;
    }

    public void SelectInitialFocusIfEmpty()
    {
        if (SelectedVisual is not null)
        {
            return;
        }

        if (FocusedElement is Visual focusedVisual && !AvaloniaInternals.DoesBelongToDevTools(focusedVisual))
        {
            SelectVisual(focusedVisual);
        }
    }

    public void SelectVisual(Visual visual)
    {
        if (TopLevel.GetTopLevel(visual) is PopupRoot popupRoot)
        {
            WatchPopupRoot(popupRoot);
        }

        SelectedVisual = visual;
        VisualSelected?.Invoke(visual);
    }

    public void RefreshFocusedElement()
    {
        UpdateFocusedElement();
    }

    public void ResetOnWindowClosed()
    {
        IsPicking = false;
        IsHotKeysActive = false;
        _pendingModifierOnlyInspect = false;
        _shouldSuppressNextAltKeyUp = false;
        _lastHostTopLevel = null;
        _lastHostScreenPoint = null;
        SelectedVisual = null;
        PointerOverRoot = null;
        PointerOverElement = null;
        FocusedElement = null;
        ClearHover();
        ClearWatchedPopupRoots();
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        _shouldSuppressNextLeftButtonUp = false;
        _shouldSuppressNextRightButtonUp = false;
        _shouldSuppressNextAltKeyUp = false;
        _pendingModifierOnlyInspect = false;
        _lastHostTopLevel = null;
        _lastHostScreenPoint = null;
        SelectedVisual = null;
        PointerOverRoot = null;
        PointerOverElement = null;
        FocusedElement = null;
        ClearHover();
        ClearWatchedPopupRoots();
        _subscriptions.Dispose();
    }

    private void OnInputPreProcess(RawInputEventArgs e)
    {
        if (_isDisposed)
        {
            return;
        }

        if (e is RawPointerEventArgs pointerArgs)
        {
            if (pointerArgs.Type is RawPointerEventType.LeftButtonDown or RawPointerEventType.RightButtonDown or RawPointerEventType.MiddleButtonDown)
            {
                _pendingModifierOnlyInspect = false;
            }

            if (IsHotKeysActive || IsPicking)
            {
                TrackPointer(pointerArgs);
            }

            if (_shouldSuppressNextLeftButtonUp && pointerArgs.Type == RawPointerEventType.LeftButtonUp)
            {
                _shouldSuppressNextLeftButtonUp = false;
                if (!AvaloniaInternals.DoesBelongToDevTools(pointerArgs.Root.FocusRoot))
                {
                    pointerArgs.Handled = true;
                    return;
                }
            }
            else if (_shouldSuppressNextLeftButtonUp && pointerArgs.Type == RawPointerEventType.LeftButtonDown)
            {
                _shouldSuppressNextLeftButtonUp = false;
            }

            if (_shouldSuppressNextRightButtonUp && pointerArgs.Type == RawPointerEventType.RightButtonUp)
            {
                _shouldSuppressNextRightButtonUp = false;
                if (!AvaloniaInternals.DoesBelongToDevTools(pointerArgs.Root.FocusRoot))
                {
                    pointerArgs.Handled = true;
                    return;
                }
            }
            else if (_shouldSuppressNextRightButtonUp && pointerArgs.Type == RawPointerEventType.RightButtonDown)
            {
                _shouldSuppressNextRightButtonUp = false;
            }

            if (IsPicking)
            {
                HandlePickPointerEvent(pointerArgs);
            }

            return;
        }

        if (_shouldSuppressNextAltKeyUp && e is RawKeyEventArgs altArgs && altArgs.Key is Key.LeftAlt or Key.RightAlt)
        {
            if (altArgs.Type == RawKeyEventType.KeyUp)
            {
                _shouldSuppressNextAltKeyUp = false;
                altArgs.Handled = true;
                return;
            }

            if (altArgs.Type == RawKeyEventType.KeyDown)
            {
                _shouldSuppressNextAltKeyUp = false;
            }
        }

        if (IsPicking && e is RawKeyEventArgs keyArgs)
        {
            if (keyArgs is { Type: RawKeyEventType.KeyDown, Key: Key.Escape })
            {
                IsPicking = false;
                keyArgs.Handled = true;
            }
            else if (keyArgs.Key is Key.LeftAlt or Key.RightAlt)
            {
                var altHeld = keyArgs.Type == RawKeyEventType.KeyDown;
                // Prevent Win32 menu/AccessKey activation while holding Alt in pick mode.
                keyArgs.Handled = true;
                if (_includeHitTestInvisible != altHeld)
                {
                    _includeHitTestInvisible = altHeld;
                    if (_lastHostTopLevel is not null)
                    {
                        UpdateHitStack(_lastHostTopLevel, _lastHostClientPoint, _lastHostScreenPoint);
                    }
                }
            }
        }
    }

    private void OnInputProcess(RawInputEventArgs e)
    {
        if (_isDisposed || e.Handled)
        {
            return;
        }

        if (e is not RawKeyEventArgs keyArgs)
        {
            return;
        }

        if (keyArgs.Type == RawKeyEventType.KeyDown)
        {
            HandleGlobalHotKeyDown(keyArgs);
        }
        else if (keyArgs.Type == RawKeyEventType.KeyUp)
        {
            HandleGlobalHotKeyUp(keyArgs);
        }
    }

    private void TrackPointer(RawPointerEventArgs e)
    {
        PointerOverRoot = e.Root;
        PointerOverElement = AvaloniaInternals.GetPointerOverElement(e.Root);

        if (AvaloniaInternals.DoesBelongToDevTools(e.Root.FocusRoot))
        {
            _lastHostTopLevel = null;
            _lastHostScreenPoint = null;
            _pendingModifierOnlyInspect = false;
            return;
        }

        if (AvaloniaInternals.TryGetTopLevel(e.Root) is { } topLevel)
        {
            if (topLevel is PopupRoot popupRoot)
            {
                WatchPopupRoot(popupRoot);
            }

            _lastHostTopLevel = topLevel;
            _lastHostClientPoint = e.Position;
            _lastHostScreenPoint = AvaloniaInternals.TryPointToScreen(topLevel, e.Position, out var screenPoint)
                ? screenPoint
                : null;
        }
    }

    private void HandlePickPointerEvent(RawPointerEventArgs e)
    {
        // Allow interacting with DevTools' own Pick button and toolbar while pick mode is active.
        if (AvaloniaInternals.DoesBelongToDevTools(e.Root.FocusRoot))
        {
            return;
        }

        if (AvaloniaInternals.TryGetTopLevel(e.Root) is not { } hostTopLevel)
        {
            return;
        }

        var screenPoint = AvaloniaInternals.TryPointToScreen(hostTopLevel, e.Position, out var sp)
            ? sp
            : (PixelPoint?)null;

        switch (e)
        {
            case RawMouseWheelEventArgs wheelArgs:
                _includeHitTestInvisible = wheelArgs.InputModifiers.HasFlag(RawInputModifiers.Alt);
                if (_currentHitStack.Count == 0)
                {
                    UpdateHitStack(hostTopLevel, wheelArgs.Position, screenPoint);
                }

                if (_currentHitStack.Count > 1)
                {
                    var direction = wheelArgs.Delta.Y < 0 ? 1 : -1;
                    _hitDepthIndex = Math.Clamp(_hitDepthIndex + direction, 0, _currentHitStack.Count - 1);
                    ApplyHoveredVisual(_currentHitStack[_hitDepthIndex]);
                }

                wheelArgs.Handled = true;
                break;

            case { Type: RawPointerEventType.Move }:
                _includeHitTestInvisible = e.InputModifiers.HasFlag(RawInputModifiers.Alt);
                UpdateHitStack(hostTopLevel, e.Position, screenPoint);
                e.Handled = true;
                break;

            case { Type: RawPointerEventType.LeftButtonDown }:
                var wasAltHeld = _includeHitTestInvisible || e.InputModifiers.HasFlag(RawInputModifiers.Alt);
                _includeHitTestInvisible = wasAltHeld;
                if (HoveredVisual is null)
                {
                    UpdateHitStack(hostTopLevel, e.Position, screenPoint);
                }

                if (HoveredVisual is { } target)
                {
                    SelectVisual(target);
                }

                IsPicking = false;
                _shouldSuppressNextLeftButtonUp = true;
                if (wasAltHeld)
                {
                    _shouldSuppressNextAltKeyUp = true;
                }

                e.Handled = true;
                break;

            case { Type: RawPointerEventType.RightButtonDown }:
                IsPicking = false;
                _shouldSuppressNextRightButtonUp = true;
                e.Handled = true;
                break;
        }
    }

    private void HandleGlobalHotKeyDown(RawKeyEventArgs e)
    {
        if (!IsHotKeysActive)
        {
            return;
        }

        if (AvaloniaInternals.MatchesKeyGesture(_hotKeys.TogglePopupFreeze, e.Key, e.Modifiers))
        {
            _pendingModifierOnlyInspect = false;
            _popupFreezeService.ToggleFreeze();
            e.Handled = true;
            return;
        }

        if (AvaloniaInternals.MatchesKeyGesture(_hotKeys.ToggleTimeFreeze, e.Key, e.Modifiers))
        {
            _pendingModifierOnlyInspect = false;
            _clockService.ToggleFreeze();
            e.Handled = true;
            return;
        }

        if (AvaloniaInternals.MatchesKeyGesture(_hotKeys.ValueFramesFreeze, e.Key, e.Modifiers))
        {
            _pendingModifierOnlyInspect = false;
            ValueFramesFreezeRequested?.Invoke(true);
            e.Handled = true;
            return;
        }

        if (AvaloniaInternals.MatchesKeyGesture(_hotKeys.ValueFramesUnfreeze, e.Key, e.Modifiers))
        {
            _pendingModifierOnlyInspect = false;
            ValueFramesFreezeRequested?.Invoke(false);
            e.Handled = true;
            return;
        }

        if (AvaloniaInternals.MatchesKeyGesture(_hotKeys.ScreenshotSelectedControl, e.Key, e.Modifiers))
        {
            _pendingModifierOnlyInspect = false;
            ScreenshotRequested?.Invoke();
            e.Handled = true;
            return;
        }

        var inspectGesture = _hotKeys.InspectHoveredControl;
        if (inspectGesture is null)
        {
            return;
        }

        if (inspectGesture.Key == Key.None)
        {
            if (IsModifierKey(e.Key))
            {
                if (AvaloniaInternals.MatchesKeyGesture(inspectGesture, e.Key, e.Modifiers) &&
                    _lastHostTopLevel is not null &&
                    !AvaloniaInternals.DoesBelongToDevTools(PointerOverRoot?.FocusRoot))
                {
                    _pendingModifierOnlyInspect = true;
                }
            }
            else
            {
                // Any non-modifier key (e.g. Ctrl+Shift+V/Z/Arrow) cancels the pending modifier-only inspect chord.
                _pendingModifierOnlyInspect = false;
            }
        }
        else if (AvaloniaInternals.MatchesKeyGesture(inspectGesture, e.Key, e.Modifiers) &&
                 _lastHostTopLevel is not null &&
                 !AvaloniaInternals.DoesBelongToDevTools(PointerOverRoot?.FocusRoot))
        {
            InspectHoveredAtLastPointer();
        }
    }

    private void HandleGlobalHotKeyUp(RawKeyEventArgs e)
    {
        if (!IsHotKeysActive ||
            !_pendingModifierOnlyInspect ||
            _hotKeys.InspectHoveredControl is not { Key: Key.None } ||
            !IsModifierKey(e.Key))
        {
            return;
        }

        _pendingModifierOnlyInspect = false;
        if (_lastHostTopLevel is not null && !AvaloniaInternals.DoesBelongToDevTools(PointerOverRoot?.FocusRoot))
        {
            InspectHoveredAtLastPointer();
        }
    }

    private static bool IsModifierKey(Key key) => key is
        Key.LeftCtrl or Key.RightCtrl or
        Key.LeftShift or Key.RightShift or
        Key.LeftAlt or Key.RightAlt or
        Key.LWin or Key.RWin;

    private void InspectHoveredAtLastPointer()
    {
        if (_lastHostTopLevel is null)
        {
            return;
        }

        var hits = HitTestAt(_lastHostTopLevel, _lastHostClientPoint, _lastHostScreenPoint);
        if (hits.Count > 0)
        {
            SelectVisual(hits[0]);
        }
    }

    private void UpdateHitStack(TopLevel root, Point clientPoint, PixelPoint? screenPoint)
    {
        var previousTop = _currentHitStack.Count > 0 ? _currentHitStack[0] : null;
        var nextStack = HitTestAt(root, clientPoint, screenPoint);

        _currentHitStack = nextStack;
        if (nextStack.Count == 0)
        {
            _hitDepthIndex = 0;
            ApplyHoveredVisual(null);
            return;
        }

        if (!ReferenceEquals(previousTop, nextStack[0]))
        {
            _hitDepthIndex = 0;
        }
        else
        {
            _hitDepthIndex = Math.Clamp(_hitDepthIndex, 0, nextStack.Count - 1);
        }

        ApplyHoveredVisual(_currentHitStack[_hitDepthIndex]);
    }

    private IReadOnlyList<Visual> HitTestAt(TopLevel root, Point clientPoint, PixelPoint? screenPoint) =>
        HitTestCore(root, clientPoint, screenPoint, _rootRegistry.GetActivePopupRoots(), _includeHitTestInvisible);

    internal static IReadOnlyList<Visual> HitTestCore(
        TopLevel root,
        Point clientPoint,
        PixelPoint? screenPoint,
        IReadOnlyList<TopLevel> popupRootsBottomToTop,
        bool includeHitTestInvisible)
    {
        if (screenPoint is { } sp)
        {
            var rootIndex = -1;
            for (var i = 0; i < popupRootsBottomToTop.Count; i++)
            {
                if (ReferenceEquals(popupRootsBottomToTop[i], root))
                {
                    rootIndex = i;
                    break;
                }
            }

            if (rootIndex >= 0)
            {
                for (var i = popupRootsBottomToTop.Count - 1; i > rootIndex; i--)
                {
                    if (!AvaloniaInternals.TryPointToClient(popupRootsBottomToTop[i], sp, out var higherPoint))
                    {
                        continue;
                    }

                    var higherHits = CollectHits(popupRootsBottomToTop[i], higherPoint, includeHitTestInvisible);
                    if (higherHits.Count > 0)
                    {
                        return higherHits;
                    }
                }

                var directPopupHits = CollectHits(root, clientPoint, includeHitTestInvisible);
                if (directPopupHits.Count > 0)
                {
                    return directPopupHits;
                }

                for (var i = rootIndex - 1; i >= 0; i--)
                {
                    if (!AvaloniaInternals.TryPointToClient(popupRootsBottomToTop[i], sp, out var lowerPoint))
                    {
                        continue;
                    }

                    var lowerHits = CollectHits(popupRootsBottomToTop[i], lowerPoint, includeHitTestInvisible);
                    if (lowerHits.Count > 0)
                    {
                        return lowerHits;
                    }
                }

                return [];
            }

            for (var i = popupRootsBottomToTop.Count - 1; i >= 0; i--)
            {
                if (!AvaloniaInternals.TryPointToClient(popupRootsBottomToTop[i], sp, out var popupPoint))
                {
                    continue;
                }

                var popupHits = CollectHits(popupRootsBottomToTop[i], popupPoint, includeHitTestInvisible);
                if (popupHits.Count > 0)
                {
                    return popupHits;
                }
            }
        }

        return CollectHits(root, clientPoint, includeHitTestInvisible);
    }

    private static List<Visual> CollectHits(Visual root, Point point, bool includeHitTestInvisible)
    {
        return root.GetVisualsAt(point, visual => IsInspectableHitVisual(visual, includeHitTestInvisible)).ToList();
    }

    private static bool IsInspectableHitVisual(Visual visual, bool includeHitTestInvisible)
    {
        if (!visual.IsVisible || visual is AdornerLayer or BoxModelAdorner)
        {
            return false;
        }

        if (AvaloniaInternals.DoesBelongToDevTools(visual))
        {
            return false;
        }

        return includeHitTestInvisible || visual is not IInputElement inputElement || inputElement.IsHitTestVisible;
    }

    private void ApplyHoveredVisual(Visual? target)
    {
        HoveredVisual = target;

        if (target is null)
        {
            DetachAdorner();
            return;
        }

        if (TopLevel.GetTopLevel(target) is PopupRoot popupRoot)
        {
            WatchPopupRoot(popupRoot);
        }

        _hoverAdorner ??= new BoxModelAdorner();
        var location = _sourceLocator.Locate(target);
        _hoverAdorner.Attach(target, location, _hitDepthIndex + 1, _currentHitStack.Count);
    }

    private void ClearHover()
    {
        _currentHitStack = [];
        _hitDepthIndex = 0;
        _includeHitTestInvisible = false;
        HoveredVisual = null;
        DetachAdorner();
    }

    private void DetachAdorner()
    {
        _hoverAdorner?.Detach();
    }

    private void OnKeyboardPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(KeyboardDevice.FocusedElement) && (IsHotKeysActive || IsPicking))
        {
            UpdateFocusedElement();
        }
    }

    private void OnRootsChanged(object? sender, EventArgs e)
    {
        var activeTopLevels = _rootRegistry.HostTopLevels;
        var activePopupRoots = _rootRegistry.GetActivePopupRoots();

        bool IsStillTracked(TopLevel? topLevel)
        {
            if (topLevel is null)
            {
                return false;
            }

            if (topLevel is PopupRoot popupRoot)
            {
                return activePopupRoots.Contains(popupRoot);
            }

            return activeTopLevels.Contains(topLevel);
        }

        if (_lastHostTopLevel is not null && !IsStillTracked(_lastHostTopLevel))
        {
            _lastHostTopLevel = null;
            _lastHostScreenPoint = null;
        }

        if ((HoveredVisual is not null && !IsStillTracked(TopLevel.GetTopLevel(HoveredVisual))) ||
            (_currentHitStack.Count > 0 && !IsStillTracked(TopLevel.GetTopLevel(_currentHitStack[0]))))
        {
            ClearHover();
        }

        if (SelectedVisual is not null && !IsStillTracked(TopLevel.GetTopLevel(SelectedVisual)))
        {
            SelectedVisual = null;
        }

        if (PointerOverRoot is not null && !IsStillTracked(AvaloniaInternals.TryGetTopLevel(PointerOverRoot)))
        {
            PointerOverRoot = null;
            PointerOverElement = null;
        }

        if (FocusedElement is Visual focusedVisual && !IsStillTracked(TopLevel.GetTopLevel(focusedVisual)))
        {
            FocusedElement = null;
        }
    }

    private void WatchPopupRoot(PopupRoot popupRoot)
    {
        if (_isDisposed || !_watchedPopupRoots.Add(popupRoot))
        {
            return;
        }

        popupRoot.Closed += OnTrackedPopupRootClosed;
    }

    private void ClearWatchedPopupRoots()
    {
        if (_watchedPopupRoots.Count == 0)
        {
            return;
        }

        foreach (var popupRoot in _watchedPopupRoots)
        {
            popupRoot.Closed -= OnTrackedPopupRootClosed;
        }

        _watchedPopupRoots.Clear();
    }

    private void OnTrackedPopupRootClosed(object? sender, EventArgs e)
    {
        if (sender is not PopupRoot closedPopupRoot)
        {
            return;
        }

        closedPopupRoot.Closed -= OnTrackedPopupRootClosed;
        _watchedPopupRoots.Remove(closedPopupRoot);

        if (ReferenceEquals(_lastHostTopLevel, closedPopupRoot))
        {
            _lastHostTopLevel = null;
            _lastHostScreenPoint = null;
        }

        if ((HoveredVisual is not null && ReferenceEquals(TopLevel.GetTopLevel(HoveredVisual), closedPopupRoot)) ||
            (_currentHitStack.Count > 0 && ReferenceEquals(TopLevel.GetTopLevel(_currentHitStack[0]), closedPopupRoot)))
        {
            ClearHover();
        }

        if (SelectedVisual is not null && ReferenceEquals(TopLevel.GetTopLevel(SelectedVisual), closedPopupRoot))
        {
            SelectedVisual = null;
        }

        if (PointerOverRoot is not null && ReferenceEquals(AvaloniaInternals.TryGetTopLevel(PointerOverRoot), closedPopupRoot))
        {
            PointerOverRoot = null;
            PointerOverElement = null;
        }

        if (FocusedElement is Visual focusedVisual && ReferenceEquals(TopLevel.GetTopLevel(focusedVisual), closedPopupRoot))
        {
            FocusedElement = null;
        }
    }

    private void UpdateFocusedElement()
    {
        var element = AvaloniaInternals.GetKeyboardDevice()?.FocusedElement;
        if (!AvaloniaInternals.DoesBelongToDevTools(element))
        {
            FocusedElement = element;
        }
    }
}