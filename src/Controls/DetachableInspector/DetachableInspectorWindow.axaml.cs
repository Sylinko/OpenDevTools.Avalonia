using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using OpenDevTools.Avalonia.Internals;
using OpenDevTools.Avalonia.Services;

namespace OpenDevTools.Avalonia.Controls.DetachableInspector;

/// <summary>
/// Frameless, transparent, taskbarless tool window hosting a DevTools inspector or property editor.
/// Opens unpinned (auto-closes when deactivated via <see cref="WindowBase.IsActive"/>) and pins in place
/// via the titlebar pin button, double-click, move drag, or resize drag — with zero reparenting flicker.
/// </summary>
internal sealed partial class DetachableInspectorWindow : Window, IDevToolsRoot, IStyleHost
{
    public const double TitlebarHeightDip = 28.0;
    public static readonly Thickness ShadowMargin = new(16, 10, 16, 22);
    private const double ResizeGripThickness = 5.0;
    private const double AnchorGapDip = 4.0;

    private readonly DevToolsSession _session;
    private readonly CompositeDisposable _subscriptions = new();
    private readonly Button _pinButton;
    private readonly DevIcon _pinIcon;
    private readonly Button _closeButton;
    private readonly ContentPresenter _bodyHost;
    private readonly Dictionary<object, Action> _watchedDropdownCleanups = [];
    private MorphingToolTipService? _toolTipService;
    private IDisposable? _pinAccentBinding;
    private bool _isPinned;
    private bool _isUserDragging;
    private bool _isUserResized;
    private bool _isClosing;

    public DetachableInspectorWindow(DevToolsSession session, DetachableInspectorDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(descriptor);
        _session = session;

        // Keep floating inspector windows isolated from host clock freeze/scaling.
        AvaloniaInternals.SetAnimatableClock(this, session.ClockService.RealClock);

        using (AvaloniaInternals.SuppressDevToolsLogs())
        {
            InitializeComponent();

            Title = string.IsNullOrWhiteSpace(descriptor.Subtitle)
                ? descriptor.Title
                : $"{descriptor.Title} · {descriptor.Subtitle}";
            WindowDecorations = WindowDecorations.None;
            TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            CanResize = true;
            ToolTip.SetServiceEnabled(this, false);

            Titlebar = BuildTitlebar(descriptor, out _pinButton, out _pinIcon, out _closeButton);

            _bodyHost = new ContentPresenter
            {
                Name = "PART_BodyHost",
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Stretch,
            };

            var dock = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(Titlebar, Dock.Top);
            dock.Children.Add(Titlebar);
            dock.Children.Add(_bodyHost);

            var cardRadius = new CornerRadius(6);
            var clipHost = new RoundedClipBorder
            {
                Name = "PART_ClipHost",
                CornerRadius = cardRadius,
                Child = dock,
            };

            var cardBorderOverlay = new Border
            {
                Name = "PART_CardBorder",
                BorderThickness = new Thickness(1),
                CornerRadius = cardRadius,
                IsHitTestVisible = false,
            };
            cardBorderOverlay.Bind(Border.BorderBrushProperty, this.GetResourceObservable("DevBorderBrush"));

            var cardLayers = new Panel();
            cardLayers.Children.Add(clipHost);
            cardLayers.Children.Add(cardBorderOverlay);

            var shadowRoot = new Border
            {
                Name = "PART_ShadowRoot",
                Margin = ShadowMargin,
                CornerRadius = cardRadius,
                Child = cardLayers,
            };
            shadowRoot.Bind(Border.BackgroundProperty, this.GetResourceObservable("DevPopupBgBrush"));
            shadowRoot.Bind(Border.BoxShadowProperty, this.GetResourceObservable("DevPopupShadow"));

            var gripOverlay = new Panel
            {
                Margin = new Thickness(
                    ShadowMargin.Left - 3,
                    ShadowMargin.Top - 3,
                    ShadowMargin.Right - 3,
                    ShadowMargin.Bottom - 3),
            };
            AddResizeGrips(gripOverlay);

            var toolTipHost = new Panel
            {
                Name = "PART_ToolTipHost",
                IsHitTestVisible = false,
            };

            var rootPanel = new Panel();
            rootPanel.Children.Add(shadowRoot);
            rootPanel.Children.Add(gripOverlay);
            rootPanel.Children.Add(toolTipHost);

            Content = rootPanel;

            AvaloniaInternals.MarkDevToolsSubtree(this);
            _toolTipService = new MorphingToolTipService(this, toolTipHost, session.ClockService.RealClock);

            if (Theme is null && this.FindResource(typeof(Window)) is ControlTheme windowTheme)
            {
                Theme = windowTheme;
            }
        }

        _subscriptions.SubscribePropertyChanged(session.Settings, OnSettingsPropertyChanged);
        ApplySettingsPreferences();

        AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);
    }

    public event EventHandler<bool>? PinnedStateChanged;

    IStyleHost? IStyleHost.StylingParent => null;

    public bool IsPinned => _isPinned;

    public Button PinButton => _pinButton;

    public Button CloseButton => _closeButton;

    public Border Titlebar { get; }

    public void AttachBody(Control content, bool wrapInScrollViewer)
    {
        content.ClearValue(Layoutable.WidthProperty);
        content.ClearValue(Layoutable.MaxHeightProperty);
        content.HorizontalAlignment = HorizontalAlignment.Stretch;
        content.VerticalAlignment = VerticalAlignment.Stretch;

        if (wrapInScrollViewer)
        {
            // Keep padding inside ScrollContentPresenter so child edge visuals sit cleanly within the viewport.
            _bodyHost.Content = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = new Border
                {
                    Padding = new Thickness(10, 8),
                    Child = content,
                },
            };
        }
        else
        {
            _bodyHost.Content = content;
        }

        AvaloniaInternals.MarkDevToolsSubtree(content);
    }

    public void SetPinned(bool pinned)
    {
        if (_isPinned == pinned)
        {
            return;
        }

        _isPinned = pinned;
        _closeButton.IsVisible = pinned;
        _pinButton.Classes.Set("active", pinned);

        _pinAccentBinding?.Dispose();
        _pinAccentBinding = null;
        if (pinned)
        {
            _pinAccentBinding = _pinIcon.Bind(DevIcon.ForegroundProperty, this.GetResourceObservable("DevAccentBrush"));
            ToolTip.SetTip(_pinButton, "Unpin window (auto-close on focus loss)");
        }
        else
        {
            _pinIcon.ClearValue(DevIcon.ForegroundProperty);
            ToolTip.SetTip(_pinButton, "Pin window (keep open on focus loss)");
        }

        PinnedStateChanged?.Invoke(this, pinned);
    }

    /// <summary>
    /// Computes the initial floating window origin (physical pixels) and total logical width (DIPs)
    /// aligned to the visible card edge (accounting for <see cref="ShadowMargin"/>).
    /// Performs a one-time working-area fit so subsequent content growth never flips across the anchor.
    /// </summary>
    internal static (PixelPoint Position, double WidthDip) CalculateInitialBounds(
        PixelPoint anchorTopLeftPx,
        Size anchorSizeDip,
        PlacementMode placement,
        double contentWidthDip,
        double estimatedBodyHeightDip,
        double desktopScaling,
        PixelRect? workingAreaPx)
    {
        var scale = double.IsFinite(desktopScaling) && desktopScaling > 0 ? desktopScaling : 1.0;

        var totalWidthDip = contentWidthDip + ShadowMargin.Left + ShadowMargin.Right;
        var totalHeightDip = estimatedBodyHeightDip + TitlebarHeightDip + ShadowMargin.Top + ShadowMargin.Bottom;

        var cardWidthPx = (int)Math.Round(contentWidthDip * scale);
        var cardHeightPx = (int)Math.Round((estimatedBodyHeightDip + TitlebarHeightDip) * scale);
        var totalWidthPx = (int)Math.Round(totalWidthDip * scale);
        var totalHeightPx = (int)Math.Round(totalHeightDip * scale);
        var anchorWidthPx = (int)Math.Round(anchorSizeDip.Width * scale);
        var anchorHeightPx = (int)Math.Round(anchorSizeDip.Height * scale);
        var shadowLeftPx = (int)Math.Round(ShadowMargin.Left * scale);
        var shadowTopPx = (int)Math.Round(ShadowMargin.Top * scale);
        var gapPx = (int)Math.Round(AnchorGapDip * scale);

        int cardX;
        int cardY;
        switch (placement)
        {
            case PlacementMode.LeftEdgeAlignedTop:
                cardX = anchorTopLeftPx.X - cardWidthPx - gapPx;
                cardY = anchorTopLeftPx.Y;
                if (workingAreaPx is { } leftArea && cardX < leftArea.X)
                {
                    var rightCandidate = anchorTopLeftPx.X + anchorWidthPx + gapPx;
                    if (rightCandidate + cardWidthPx <= leftArea.Right ||
                        leftArea.Right - rightCandidate > anchorTopLeftPx.X - leftArea.X)
                    {
                        cardX = rightCandidate;
                    }
                }

                break;

            case PlacementMode.BottomEdgeAlignedLeft:
                cardX = anchorTopLeftPx.X;
                cardY = anchorTopLeftPx.Y + anchorHeightPx + gapPx;
                if (workingAreaPx is { } bottomLeftArea && cardY + cardHeightPx > bottomLeftArea.Bottom)
                {
                    var aboveCandidate = anchorTopLeftPx.Y - cardHeightPx - gapPx;
                    if (aboveCandidate >= bottomLeftArea.Y ||
                        anchorTopLeftPx.Y - bottomLeftArea.Y > bottomLeftArea.Bottom - cardY)
                    {
                        cardY = aboveCandidate;
                    }
                }

                break;

            default:
                cardX = anchorTopLeftPx.X + anchorWidthPx - cardWidthPx;
                cardY = anchorTopLeftPx.Y + anchorHeightPx + gapPx;
                if (workingAreaPx is { } bottomRightArea && cardY + cardHeightPx > bottomRightArea.Bottom)
                {
                    var aboveCandidate = anchorTopLeftPx.Y - cardHeightPx - gapPx;
                    if (aboveCandidate >= bottomRightArea.Y ||
                        anchorTopLeftPx.Y - bottomRightArea.Y > bottomRightArea.Bottom - cardY)
                    {
                        cardY = aboveCandidate;
                    }
                }

                break;
        }

        var posX = cardX - shadowLeftPx;
        var posY = cardY - shadowTopPx;

        if (workingAreaPx is { } area)
        {
            var maxX = Math.Max(area.X, area.Right - totalWidthPx);
            var maxY = Math.Max(area.Y, area.Bottom - totalHeightPx);
            posX = Math.Clamp(posX, area.X, maxX);
            posY = Math.Clamp(posY, area.Y, maxY);
        }

        return (new PixelPoint(posX, posY), totalWidthDip);
    }

    internal void SimulateDeactivatedForTest()
    {
        if (_isPinned || _isClosing || _isUserDragging)
        {
            return;
        }

        Dispatcher.UIThread.Post(() => EvaluateLightDismiss(isActive: false), DispatcherPriority.Input);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsActiveProperty && !IsActive)
        {
            ScheduleLightDismissCheck();
        }
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (_isUserResized || !IsVisible || !e.HeightChanged)
        {
            return;
        }

        try
        {
            var screen = Screens.ScreenFromPoint(Position);
            if (screen is not { WorkingArea: var area })
            {
                return;
            }

            var scale = double.IsFinite(DesktopScaling) && DesktopScaling > 0 ? DesktopScaling : 1.0;
            var winHeightPx = (int)Math.Round(e.NewSize.Height * scale);
            if (Position.Y + winHeightPx <= area.Bottom)
            {
                return;
            }

            // Gently slide upward when growing past the bottom edge — never flip across the anchor.
            var newY = Math.Max(area.Y, area.Bottom - winHeightPx);
            if (newY != Position.Y)
            {
                Position = new PixelPoint(Position.X, newY);
            }
        }
        catch
        {
            // Ignore screen lookup failures in headless tests.
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        using var _ = AvaloniaInternals.SuppressDevToolsLogs();
        return base.MeasureOverride(availableSize);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        using var _ = AvaloniaInternals.SuppressDevToolsLogs();
        return base.ArrangeOverride(finalSize);
    }

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        AvaloniaInternals.MarkDevToolsSubtree(this);
    }

    protected override void OnClosed(EventArgs e)
    {
        _isClosing = true;
        foreach (var cleanup in _watchedDropdownCleanups.Values.ToArray())
        {
            cleanup();
        }

        _watchedDropdownCleanups.Clear();
        _bodyHost.Content = null;
        _pinAccentBinding?.Dispose();
        _pinAccentBinding = null;
        _toolTipService?.Dispose();
        _toolTipService = null;
        _subscriptions.Dispose();
        base.OnClosed(e);
    }

    private Border BuildTitlebar(
        DetachableInspectorDescriptor descriptor,
        out Button pinButton,
        out DevIcon pinIcon,
        out Button closeButton)
    {
        var titleText = new TextBlock
        {
            Text = descriptor.Title,
            FontSize = 11.5,
            FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        ToolTipAssist.SetShowWhenTrimmed(titleText, true);

        var titleCluster = new DockPanel
        {
            LastChildFill = false,
            VerticalAlignment = VerticalAlignment.Center,
            ClipToBounds = true,
        };
        DockPanel.SetDock(titleText, Dock.Left);
        titleCluster.Children.Add(titleText);

        if (!string.IsNullOrWhiteSpace(descriptor.Subtitle))
        {
            var subtitleText = new TextBlock
            {
                Classes = { "muted", "mono" },
                Text = descriptor.Subtitle,
                FontSize = 10.5,
                Margin = new Thickness(6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            ToolTipAssist.SetShowWhenTrimmed(subtitleText, true);
            titleCluster.Children.Add(subtitleText);
        }

        pinIcon = new DevIcon { Kind = DevIconKind.Pin, Size = 12 };
        pinButton = new Button
        {
            Name = "PART_PinButton",
            Classes = { "dev-icon-btn" },
            Width = 22,
            Height = 22,
            Margin = new Thickness(0, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Content = pinIcon,
        };
        ToolTip.SetTip(pinButton, "Pin window (keep open on focus loss)");
        pinButton.Click += (_, _) => SetPinned(!_isPinned);

        closeButton = new Button
        {
            Name = "PART_CloseButton",
            Classes = { "dev-icon-btn" },
            Width = 22,
            Height = 22,
            Margin = new Thickness(6, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            IsVisible = false,
            Content = new DevIcon { Kind = DevIconKind.Close, Size = 12 },
        };
        ToolTip.SetTip(closeButton, "Close (Esc)");
        closeButton.Click += (_, _) => Close();

        var row = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(pinButton, Dock.Left);
        DockPanel.SetDock(closeButton, Dock.Right);
        row.Children.Add(pinButton);
        row.Children.Add(closeButton);
        row.Children.Add(titleCluster);

        var titlebar = new Border
        {
            Name = "PART_Titlebar",
            Classes = { "dev-floating-titlebar" },
            Height = TitlebarHeightDip,
            Padding = new Thickness(6, 0, 6, 0),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Cursor = Cursor.Default,
            Child = row,
        };
        titlebar.Bind(Border.BackgroundProperty, this.GetResourceObservable("DevHeaderBrush"));
        titlebar.Bind(Border.BorderBrushProperty, this.GetResourceObservable("DevBorderBrush"));

        titlebar.PointerPressed += OnTitlebarPointerPressed;

        return titlebar;
    }

    private void AddResizeGrips(Panel rootPanel)
    {
        AddGrip(rootPanel, WindowEdge.North, HorizontalAlignment.Stretch, VerticalAlignment.Top, new Thickness(ResizeGripThickness, 0), StandardCursorType.SizeNorthSouth, height: ResizeGripThickness);
        AddGrip(rootPanel, WindowEdge.South, HorizontalAlignment.Stretch, VerticalAlignment.Bottom, new Thickness(ResizeGripThickness, 0), StandardCursorType.SizeNorthSouth, height: ResizeGripThickness);
        AddGrip(rootPanel, WindowEdge.West, HorizontalAlignment.Left, VerticalAlignment.Stretch, new Thickness(0, ResizeGripThickness), StandardCursorType.SizeWestEast, width: ResizeGripThickness);
        AddGrip(rootPanel, WindowEdge.East, HorizontalAlignment.Right, VerticalAlignment.Stretch, new Thickness(0, ResizeGripThickness), StandardCursorType.SizeWestEast, width: ResizeGripThickness);
        AddGrip(rootPanel, WindowEdge.NorthWest, HorizontalAlignment.Left, VerticalAlignment.Top, default, StandardCursorType.TopLeftCorner, width: ResizeGripThickness + 3, height: ResizeGripThickness + 3);
        AddGrip(rootPanel, WindowEdge.NorthEast, HorizontalAlignment.Right, VerticalAlignment.Top, default, StandardCursorType.TopRightCorner, width: ResizeGripThickness + 3, height: ResizeGripThickness + 3);
        AddGrip(rootPanel, WindowEdge.SouthWest, HorizontalAlignment.Left, VerticalAlignment.Bottom, default, StandardCursorType.BottomLeftCorner, width: ResizeGripThickness + 3, height: ResizeGripThickness + 3);
        AddGrip(rootPanel, WindowEdge.SouthEast, HorizontalAlignment.Right, VerticalAlignment.Bottom, default, StandardCursorType.BottomRightCorner, width: ResizeGripThickness + 3, height: ResizeGripThickness + 3);
    }

    private void AddGrip(
        Panel rootPanel,
        WindowEdge edge,
        HorizontalAlignment hAlign,
        VerticalAlignment vAlign,
        Thickness margin,
        StandardCursorType cursor,
        double? width = null,
        double? height = null)
    {
        var grip = new Border
        {
            Background = Brushes.Transparent,
            HorizontalAlignment = hAlign,
            VerticalAlignment = vAlign,
            Margin = margin,
            Cursor = new Cursor(cursor),
        };
        if (width is { } w)
        {
            grip.Width = w;
        }

        if (height is { } h)
        {
            grip.Height = h;
        }

        grip.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                return;
            }

            if (!_isUserResized)
            {
                _isUserResized = true;
                var currentSize = Bounds.Size;
                SizeToContent = SizeToContent.Manual;
                Width = currentSize.Width;
                Height = currentSize.Height;
                MaxHeight = double.PositiveInfinity;
            }

            _isUserDragging = true;
            try
            {
                SetPinned(true);
                BeginResizeDrag(edge, e);
            }
            finally
            {
                _isUserDragging = false;
            }

            e.Handled = true;
        };

        rootPanel.Children.Add(grip);
    }

    private void OnTitlebarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (IsInsideButton(e.Source as Visual) || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (e.ClickCount >= 2)
        {
            SetPinned(!_isPinned);
            e.Handled = true;
            return;
        }

        _isUserDragging = true;
        try
        {
            SetPinned(true);
            BeginMoveDrag(e);
        }
        finally
        {
            _isUserDragging = false;
        }

        e.Handled = true;
    }

    private void ScheduleLightDismissCheck()
    {
        if (_isPinned || _isClosing || _isUserDragging)
        {
            return;
        }

        Dispatcher.UIThread.Post(() => EvaluateLightDismiss(IsActive), DispatcherPriority.Input);
    }

    private void EvaluateLightDismiss(bool isActive)
    {
        if (_isPinned || isActive || _isClosing || _isUserDragging)
        {
            return;
        }

        if (TryAttachToOpenChildPopup())
        {
            return;
        }

        Close();
    }

    private bool TryAttachToOpenChildPopup()
    {
        foreach (var descendant in this.GetVisualDescendants())
        {
            if (descendant is ComboBox { IsDropDownOpen: true } comboBox)
            {
                WatchComboBox(comboBox);
                return true;
            }

            if (descendant is AutoCompleteBox { IsDropDownOpen: true } autoCompleteBox)
            {
                WatchAutoCompleteBox(autoCompleteBox);
                return true;
            }
        }

        return false;
    }

    private void WatchComboBox(ComboBox comboBox)
    {
        if (_watchedDropdownCleanups.ContainsKey(comboBox))
        {
            return;
        }

        void OnDropDownClosed(object? _, EventArgs __)
        {
            comboBox.DropDownClosed -= OnDropDownClosed;
            _watchedDropdownCleanups.Remove(comboBox);
            ScheduleLightDismissCheck();
        }

        _watchedDropdownCleanups[comboBox] = () => comboBox.DropDownClosed -= OnDropDownClosed;
        comboBox.DropDownClosed += OnDropDownClosed;
    }

    private void WatchAutoCompleteBox(AutoCompleteBox autoCompleteBox)
    {
        if (_watchedDropdownCleanups.ContainsKey(autoCompleteBox))
        {
            return;
        }

        void OnDropDownClosed(object? _, EventArgs __)
        {
            autoCompleteBox.DropDownClosed -= OnDropDownClosed;
            _watchedDropdownCleanups.Remove(autoCompleteBox);
            ScheduleLightDismissCheck();
        }

        _watchedDropdownCleanups[autoCompleteBox] = () => autoCompleteBox.DropDownClosed -= OnDropDownClosed;
        autoCompleteBox.DropDownClosed += OnDropDownClosed;
    }

    private static bool IsInsideButton(Visual? visual)
    {
        var current = visual;
        while (current is not null)
        {
            if (current is Button)
            {
                return true;
            }

            current = current.GetVisualParent();
        }

        return false;
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || e.Handled)
        {
            return;
        }

        if ((e.Source as Visual)?.GetSelfAndVisualAncestors().Any(static v =>
                v is ComboBox { IsDropDownOpen: true } or AutoCompleteBox { IsDropDownOpen: true }) == true)
        {
            return;
        }

        Close();
        e.Handled = true;
    }

    private void OnSettingsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DevToolsSettingsService.Theme)
            or nameof(DevToolsSettingsService.Density)
            or nameof(DevToolsSettingsService.AlternatingPropertyRows))
        {
            ApplySettingsPreferences();
        }
    }

    private void ApplySettingsPreferences()
    {
        RequestedThemeVariant = _session.Settings.Theme switch
        {
            DevToolsThemePreference.Light => ThemeVariant.Light,
            DevToolsThemePreference.Dark => ThemeVariant.Dark,
            _ => ThemeVariant.Default,
        };
        Classes.Set("comfortable", _session.Settings.Density == DevToolsDensity.Comfortable);
        Classes.Set("large", _session.Settings.Density == DevToolsDensity.Large);
        Classes.Set("zebra-rows", _session.Settings.AlternatingPropertyRows);
    }
}
