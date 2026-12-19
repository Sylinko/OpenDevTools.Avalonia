using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace ClassicDiagnostics.Avalonia.Controls;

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

    internal static void UpdateTrimmedToolTip(TextBlock textBlock)
    {
        if (!GetShowWhenTrimmed(textBlock))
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
        private bool _isListeningLayout;

        public TrimmedSubscription(TextBlock textBlock)
        {
            _textBlock = textBlock;
            _textBlock.AttachedToVisualTree += OnAttached;
            _textBlock.DetachedFromVisualTree += OnDetached;

            if (_textBlock.IsAttachedToVisualTree())
            {
                AttachLayout();
            }
        }

        public void Dispose()
        {
            _textBlock.AttachedToVisualTree -= OnAttached;
            _textBlock.DetachedFromVisualTree -= OnDetached;
            DetachLayout();
        }

        private void OnAttached(object? sender, VisualTreeAttachmentEventArgs e)
        {
            AttachLayout();
            UpdateTrimmedToolTip(_textBlock);
        }

        private void OnDetached(object? sender, VisualTreeAttachmentEventArgs e)
        {
            DetachLayout();
        }

        private void AttachLayout()
        {
            if (_isListeningLayout)
            {
                return;
            }

            _textBlock.LayoutUpdated += OnLayoutUpdated;
            _isListeningLayout = true;
        }

        private void DetachLayout()
        {
            if (!_isListeningLayout)
            {
                return;
            }

            _textBlock.LayoutUpdated -= OnLayoutUpdated;
            _isListeningLayout = false;
        }

        private void OnLayoutUpdated(object? sender, EventArgs e)
        {
            UpdateTrimmedToolTip(_textBlock);
        }
    }
}
