using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;

namespace OpenDevTools.Avalonia.Controls;

/// <summary>
/// Attached helpers for tooltips:
/// - <see cref="IsPassThroughProperty"/> lets pointer input pass through tooltip popup windows.
/// - <see cref="ShowWhenTrimmedProperty"/> shows a tooltip only when a <see cref="TextBlock"/> is actually truncated.
/// </summary>
internal static class ToolTipAssist
{
    public static readonly AttachedProperty<bool> IsPassThroughProperty =
        AvaloniaProperty.RegisterAttached<ToolTip, bool>("IsPassThrough", typeof(ToolTipAssist));

    public static readonly AttachedProperty<bool> ShowWhenTrimmedProperty =
        AvaloniaProperty.RegisterAttached<TextBlock, bool>("ShowWhenTrimmed", typeof(ToolTipAssist));

    public static readonly AttachedProperty<object?> TrimmedTipProperty =
        AvaloniaProperty.RegisterAttached<TextBlock, object?>("TrimmedTip", typeof(ToolTipAssist));

    public static readonly AttachedProperty<double> MaxWidthProperty =
        AvaloniaProperty.RegisterAttached<Control, double>("MaxWidth", typeof(ToolTipAssist), double.NaN);

    public static readonly AttachedProperty<double> MaxHeightProperty =
        AvaloniaProperty.RegisterAttached<Control, double>("MaxHeight", typeof(ToolTipAssist), double.NaN);

    public static readonly AttachedProperty<Thickness?> PaddingProperty =
        AvaloniaProperty.RegisterAttached<Control, Thickness?>("Padding", typeof(ToolTipAssist));

    public static readonly AttachedProperty<IDataTemplate?> ContentTemplateProperty =
        AvaloniaProperty.RegisterAttached<Control, IDataTemplate?>("ContentTemplate", typeof(ToolTipAssist));

    private static readonly AttachedProperty<PopupSubscription?> PopupSubscriptionProperty =
        AvaloniaProperty.RegisterAttached<ToolTip, PopupSubscription?>("PopupSubscription", typeof(ToolTipAssist));

    private static readonly AttachedProperty<TrimmedSubscription?> TrimmedSubscriptionProperty =
        AvaloniaProperty.RegisterAttached<TextBlock, TrimmedSubscription?>("TrimmedSubscription", typeof(ToolTipAssist));

    static ToolTipAssist()
    {
        IsPassThroughProperty.Changed.AddClassHandler<ToolTip>(OnIsPassThroughChanged);
        ShowWhenTrimmedProperty.Changed.AddClassHandler<TextBlock>(OnShowWhenTrimmedChanged);
        TrimmedTipProperty.Changed.AddClassHandler<TextBlock>(OnTrimmedTipChanged);
    }

    public static bool GetIsPassThrough(ToolTip toolTip) => toolTip.GetValue(IsPassThroughProperty);

    public static void SetIsPassThrough(ToolTip toolTip, bool value) => toolTip.SetValue(IsPassThroughProperty, value);

    public static bool GetShowWhenTrimmed(TextBlock textBlock) => textBlock.GetValue(ShowWhenTrimmedProperty);

    public static void SetShowWhenTrimmed(TextBlock textBlock, bool value) => textBlock.SetValue(ShowWhenTrimmedProperty, value);

    public static object? GetTrimmedTip(TextBlock textBlock) => textBlock.GetValue(TrimmedTipProperty);

    public static void SetTrimmedTip(TextBlock textBlock, object? value) => textBlock.SetValue(TrimmedTipProperty, value);

    public static double GetMaxWidth(Control control) => control.GetValue(MaxWidthProperty);

    public static void SetMaxWidth(Control control, double value) => control.SetValue(MaxWidthProperty, value);

    public static double GetMaxHeight(Control control) => control.GetValue(MaxHeightProperty);

    public static void SetMaxHeight(Control control, double value) => control.SetValue(MaxHeightProperty, value);

    public static Thickness? GetPadding(Control control) => control.GetValue(PaddingProperty);

    public static void SetPadding(Control control, Thickness? value) => control.SetValue(PaddingProperty, value);

    public static IDataTemplate? GetContentTemplate(Control control) => control.GetValue(ContentTemplateProperty);

    public static void SetContentTemplate(Control control, IDataTemplate? value) => control.SetValue(ContentTemplateProperty, value);

    internal static void UpdateTrimmedToolTip(TextBlock textBlock)
    {
        if (!GetShowWhenTrimmed(textBlock) || !textBlock.IsAttachedToVisualTree())
        {
            return;
        }

        var isTrimmed = textBlock.TextLayout.TextLines.Any(static line => line.HasCollapsed);
        ToolTip.SetTip(textBlock, isTrimmed ? GetTrimmedTip(textBlock) ?? textBlock.Text : null);
    }

    private static void OnIsPassThroughChanged(ToolTip toolTip, AvaloniaPropertyChangedEventArgs args)
    {
        toolTip.AttachedToVisualTree -= OnToolTipAttached;
        toolTip.DetachedFromVisualTree -= OnToolTipDetached;
        DetachPopup(toolTip);

        if (!GetIsPassThrough(toolTip))
        {
            return;
        }

        toolTip.IsHitTestVisible = false;
        toolTip.AttachedToVisualTree += OnToolTipAttached;
        toolTip.DetachedFromVisualTree += OnToolTipDetached;

        if (toolTip.IsAttachedToVisualTree())
        {
            AttachPopup(toolTip);
        }
    }

    private static void OnToolTipAttached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is ToolTip toolTip)
        {
            AttachPopup(toolTip);
        }
    }

    private static void OnToolTipDetached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is ToolTip toolTip)
        {
            DetachPopup(toolTip);
        }
    }

    private static void AttachPopup(ToolTip toolTip)
    {
        if (toolTip.GetValue(PopupSubscriptionProperty) is not null || toolTip.Parent is not Popup popup)
        {
            return;
        }

        toolTip.SetValue(PopupSubscriptionProperty, new PopupSubscription(toolTip, popup));
    }

    private static void DetachPopup(ToolTip toolTip)
    {
        toolTip.GetValue(PopupSubscriptionProperty)?.Dispose();
        toolTip.ClearValue(PopupSubscriptionProperty);
    }

    private static void OnShowWhenTrimmedChanged(TextBlock textBlock, AvaloniaPropertyChangedEventArgs args)
    {
        textBlock.GetValue(TrimmedSubscriptionProperty)?.Dispose();
        textBlock.ClearValue(TrimmedSubscriptionProperty);

        if (!GetShowWhenTrimmed(textBlock))
        {
            ToolTip.SetTip(textBlock, null);
            return;
        }

        textBlock.SetValue(TrimmedSubscriptionProperty, new TrimmedSubscription(textBlock));
        UpdateTrimmedToolTip(textBlock);
    }

    private static void OnTrimmedTipChanged(TextBlock textBlock, AvaloniaPropertyChangedEventArgs args)
    {
        if (GetShowWhenTrimmed(textBlock))
        {
            UpdateTrimmedToolTip(textBlock);
        }
    }

    private sealed class PopupSubscription : IDisposable
    {
        private readonly ToolTip _toolTip;
        private readonly Popup _popup;

        public PopupSubscription(ToolTip toolTip, Popup popup)
        {
            _toolTip = toolTip;
            _popup = popup;
            _popup.Opened += OnPopupOpened;
            _toolTip.Loaded += OnToolTipLoaded;
            ApplyPassThrough();
        }

        public void Dispose()
        {
            _popup.Opened -= OnPopupOpened;
            _toolTip.Loaded -= OnToolTipLoaded;
        }

        private void OnPopupOpened(object? sender, EventArgs e) => ApplyPassThrough();

        private void OnToolTipLoaded(object? sender, RoutedEventArgs e) => ApplyPassThrough();

        private void ApplyPassThrough()
        {
            _toolTip.IsHitTestVisible = false;
            _popup.IsHitTestVisible = false;
        }
    }

    private sealed class TrimmedSubscription : IDisposable
    {
        private readonly TextBlock _textBlock;
        private bool _isListening;

        public TrimmedSubscription(TextBlock textBlock)
        {
            _textBlock = textBlock;
            _textBlock.AttachedToVisualTree += OnAttached;
            _textBlock.DetachedFromVisualTree += OnDetached;

            if (_textBlock.IsAttachedToVisualTree())
            {
                AttachListeners();
            }
        }

        public void Dispose()
        {
            _textBlock.AttachedToVisualTree -= OnAttached;
            _textBlock.DetachedFromVisualTree -= OnDetached;
            DetachListeners();
        }

        private void OnAttached(object? sender, VisualTreeAttachmentEventArgs e)
        {
            AttachListeners();
            UpdateTrimmedToolTip(_textBlock);
        }

        private void OnDetached(object? sender, VisualTreeAttachmentEventArgs e)
        {
            DetachListeners();
        }

        private void AttachListeners()
        {
            if (_isListening)
            {
                return;
            }

            _textBlock.SizeChanged += OnSizeChanged;
            _textBlock.PointerEntered += OnPointerEntered;
            _textBlock.PropertyChanged += OnPropertyChanged;
            _isListening = true;
        }

        private void DetachListeners()
        {
            if (!_isListening)
            {
                return;
            }

            _textBlock.SizeChanged -= OnSizeChanged;
            _textBlock.PointerEntered -= OnPointerEntered;
            _textBlock.PropertyChanged -= OnPropertyChanged;
            _isListening = false;
        }

        private void OnSizeChanged(object? sender, SizeChangedEventArgs e)
        {
            UpdateTrimmedToolTip(_textBlock);
        }

        private void OnPointerEntered(object? sender, PointerEventArgs e)
        {
            UpdateTrimmedToolTip(_textBlock);
        }

        private void OnPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property == TextBlock.TextProperty || e.Property == TextBlock.InlinesProperty)
            {
                UpdateTrimmedToolTip(_textBlock);
            }
        }
    }
}
