using System.Collections.Specialized;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace ClassicDiagnostics.Avalonia.Controls;

/// <summary>
/// Joins adjacent child controls visually by merging shared borders and rounding only the outer ends.
/// Ported and refined from ShadUI ControlGroup with visual-tree attach/detach lifecycle and themed border preservation.
/// </summary>
internal sealed class ControlGroup : StackPanel
{
    public static readonly StyledProperty<CornerRadius> CornerRadiusProperty =
        Border.CornerRadiusProperty.AddOwner<ControlGroup>();

    public static readonly StyledProperty<IBrush?> BorderBrushProperty =
        Border.BorderBrushProperty.AddOwner<ControlGroup>();

    public static readonly StyledProperty<Thickness> BorderThicknessProperty =
        Border.BorderThicknessProperty.AddOwner<ControlGroup>();

    private readonly HashSet<Control> _listeningChildren = [];

    static ControlGroup()
    {
        CornerRadiusProperty.OverrideDefaultValue<ControlGroup>(new CornerRadius(3));
        BorderThicknessProperty.OverrideDefaultValue<ControlGroup>(new Thickness(1));
        AffectsRender<ControlGroup>(CornerRadiusProperty, BorderBrushProperty, BorderThicknessProperty);
    }

    public ControlGroup()
    {
        Orientation = Orientation.Horizontal;
        Spacing = 0;
        Classes.Add("dev-control-group");
    }

    public CornerRadius CornerRadius
    {
        get => GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    public IBrush? BorderBrush
    {
        get => GetValue(BorderBrushProperty);
        set => SetValue(BorderBrushProperty, value);
    }

    public Thickness BorderThickness
    {
        get => GetValue(BorderThicknessProperty);
        set => SetValue(BorderThicknessProperty, value);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        foreach (var child in Children.OfType<Control>())
        {
            StartListening(child);
        }

        UpdateChildrenStyles();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        foreach (var child in _listeningChildren)
        {
            child.PropertyChanged -= HandleChildPropertyChanged;
        }

        _listeningChildren.Clear();
    }

    protected override void ChildrenChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        base.ChildrenChanged(sender, e);

        switch (e.Action)
        {
            case NotifyCollectionChangedAction.Add:
                if (e.NewItems is not null)
                {
                    foreach (var item in e.NewItems.OfType<Control>())
                    {
                        StartListening(item);
                    }
                }

                break;

            case NotifyCollectionChangedAction.Remove:
                if (e.OldItems is not null)
                {
                    foreach (var item in e.OldItems.OfType<Control>())
                    {
                        StopListening(item);
                    }
                }

                break;

            case NotifyCollectionChangedAction.Replace:
                if (e.OldItems is not null)
                {
                    foreach (var item in e.OldItems.OfType<Control>())
                    {
                        StopListening(item);
                    }
                }

                if (e.NewItems is not null)
                {
                    foreach (var item in e.NewItems.OfType<Control>())
                    {
                        StartListening(item);
                    }
                }

                break;

            case NotifyCollectionChangedAction.Reset:
                foreach (var child in _listeningChildren.ToArray())
                {
                    StopListening(child);
                }

                foreach (var child in Children.OfType<Control>())
                {
                    StartListening(child);
                }

                break;
        }

        UpdateChildrenStyles();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == OrientationProperty ||
            change.Property == CornerRadiusProperty ||
            change.Property == BorderBrushProperty ||
            change.Property == BorderThicknessProperty)
        {
            UpdateChildrenStyles();
        }
    }

    private void StartListening(Control control)
    {
        if (_listeningChildren.Add(control))
        {
            control.PropertyChanged += HandleChildPropertyChanged;
        }
    }

    private void StopListening(Control control)
    {
        if (_listeningChildren.Remove(control))
        {
            control.PropertyChanged -= HandleChildPropertyChanged;
        }
    }

    private void HandleChildPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == IsVisibleProperty ||
            (sender is ContentPresenter && e.Property == ContentPresenter.ChildProperty))
        {
            UpdateChildrenStyles();
        }
    }

    private void UpdateChildrenStyles()
    {
        var visibleChildren = Children.Where(c => c.IsVisible).ToArray();
        var count = visibleChildren.Length;
        if (count == 0)
        {
            return;
        }

        var orientation = Orientation;
        var radius = CornerRadius;
        var brush = BorderBrush;
        var thickness = BorderThickness;

        for (var i = 0; i < count; i++)
        {
            var child = visibleChildren[i];
            CornerRadius cornerRadius;

            if (count > 1 && i > 0)
            {
                if (orientation == Orientation.Horizontal)
                {
                    child.Margin = new Thickness(-thickness.Left, 0, 0, 0);
                    cornerRadius = i == count - 1
                        ? new CornerRadius(0, radius.TopRight, radius.BottomRight, 0)
                        : default;
                }
                else
                {
                    child.Margin = new Thickness(0, -thickness.Top, 0, 0);
                    cornerRadius = i == count - 1
                        ? new CornerRadius(0, 0, radius.BottomRight, radius.BottomLeft)
                        : default;
                }
            }
            else
            {
                child.Margin = new Thickness(0);
                cornerRadius = count == 1
                    ? radius
                    : orientation == Orientation.Horizontal
                        ? new CornerRadius(radius.TopLeft, 0, 0, radius.BottomLeft)
                        : new CornerRadius(radius.TopLeft, radius.TopRight, 0, 0);
            }

            while (true)
            {
                switch (child)
                {
                    case TemplatedControl templatedControl:
                        if (brush is not null)
                        {
                            templatedControl.BorderBrush = brush;
                        }

                        templatedControl.BorderThickness = thickness;
                        templatedControl.CornerRadius = cornerRadius;
                        break;

                    case Border border:
                        if (brush is not null)
                        {
                            border.BorderBrush = brush;
                        }

                        border.BorderThickness = thickness;
                        border.CornerRadius = cornerRadius;
                        break;

                    case ContentPresenter { Child: { } nestedChild }:
                        child = nestedChild;
                        continue;
                }

                break;
            }
        }
    }
}
