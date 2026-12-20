using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using OpenDevTools.Avalonia.Common;
using OpenDevTools.Avalonia.Controls;

namespace OpenDevTools.Avalonia.Views.Elements.Properties.Editors;

internal static class SpecializedEditorHelpers
{
    private static readonly IBrush CheckerboardBrush = CreateCheckerboardBrush();
    private static readonly IBrush SwatchBorderBrush = new SolidColorBrush(Color.FromArgb(90, 128, 128, 128));

    private static IBrush CreateCheckerboardBrush()
    {
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing
        {
            Brush = new SolidColorBrush(Color.FromRgb(220, 224, 230)),
            Geometry = new RectangleGeometry(new Rect(0, 0, 8, 8)),
        });
        group.Children.Add(new GeometryDrawing
        {
            Brush = new SolidColorBrush(Color.FromRgb(176, 182, 190)),
            Geometry = Geometry.Parse("M 0 0 L 4 0 L 4 4 L 0 4 Z M 4 4 L 8 4 L 8 8 L 4 8 Z"),
        });

        return new DrawingBrush(group)
        {
            DestinationRect = new RelativeRect(0, 0, 8, 8, RelativeUnit.Absolute),
            SourceRect = new RelativeRect(0, 0, 8, 8, RelativeUnit.Absolute),
            TileMode = TileMode.Tile,
        };
    }

    public static Control CreateInlineSwatchRow(
        Control? previewControl,
        string summary,
        bool isUnset,
        bool isReadOnly,
        string flyoutTooltip,
        Func<Control> flyoutContentFactory,
        out TextBlock summaryText,
        out Button triggerButton,
        out Control lifecycleHost)
    {
        return CreateInlineSwatchRow(
            previewControl,
            summary,
            isUnset,
            isReadOnly,
            flyoutTooltip,
            flyoutContentFactory,
            out summaryText,
            out triggerButton,
            out _,
            out lifecycleHost);
    }

    public static Control CreateInlineSwatchRow(
        Control? previewControl,
        string summary,
        bool isUnset,
        bool isReadOnly,
        string flyoutTooltip,
        Func<Control> flyoutContentFactory,
        out TextBlock summaryText,
        out Button triggerButton,
        out Button? previewButton,
        out Control lifecycleHost)
    {
        var hasPreview = previewControl is not null;
        var text = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            FontSize = 11.5,
            Text = summary,
            Opacity = isUnset ? 0.65 : 1.0,
            Margin = hasPreview ? default : new Thickness(6, 0, 0, 0),
        };
        ToolTipAssist.SetShowWhenTrimmed(text, true);
        ToolTipAssist.SetTrimmedTip(text, summary);
        summaryText = text;

        var editBtn = new Button
        {
            Classes = { "dev-icon-btn", "dev-row-icon-btn" },
            Margin = new Thickness(4, 0, 1, 0),
            IsEnabled = !isReadOnly,
            Content = new DevIcon { Kind = DevIconKind.Edit },
        };
        ToolTip.SetTip(editBtn, flyoutTooltip);
        triggerButton = editBtn;

        void OpenFlyout(Control anchor)
        {
            if (isReadOnly)
            {
                return;
            }

            var flyout = new Flyout
            {
                Placement = PlacementMode.BottomEdgeAlignedRight,
                Content = flyoutContentFactory(),
            };
            flyout.ShowAt(anchor);
        }

        editBtn.Click += (_, _) => OpenFlyout(editBtn);

        var panel = new DockPanel
        {
            LastChildFill = true,
            VerticalAlignment = VerticalAlignment.Center,
        };
        DockPanel.SetDock(editBtn, Dock.Right);
        panel.Children.Add(editBtn);

        if (previewControl is not null)
        {
            var previewBtn = new Button
            {
                Padding = new Thickness(0),
                Margin = new Thickness(0, 0, 6, 0),
                MinWidth = 0,
                MinHeight = 0,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Cursor = isReadOnly ? Cursor.Default : DevCursors.Hand,
                VerticalAlignment = VerticalAlignment.Center,
                Content = previewControl,
            };
            previewBtn.Click += (_, _) => OpenFlyout(previewBtn);
            DockPanel.SetDock(previewBtn, Dock.Left);
            panel.Children.Add(previewBtn);
            previewButton = previewBtn;
        }
        else
        {
            previewButton = null;
        }

        panel.Children.Add(text);
        lifecycleHost = panel;
        return panel;
    }

    public static Border CreatePreviewSwatch(double width, double height, double cornerRadius, IBrush? previewBrush)
    {
        var checker = new Border
        {
            Width = width,
            Height = height,
            CornerRadius = new CornerRadius(cornerRadius),
            Background = CheckerboardBrush,
            BorderThickness = new Thickness(1),
            BorderBrush = SwatchBorderBrush,
            Child = new Border
            {
                CornerRadius = new CornerRadius(Math.Max(0, cornerRadius - 1)),
                Background = previewBrush ?? Brushes.Transparent,
            },
        };

        return checker;
    }

    public static string FormatBrushSummary(object? value)
    {
        return value switch
        {
            null => "(null)",
            Color color => color.ToString(),
            ISolidColorBrush solid when Math.Abs(solid.Opacity - 1.0) < 0.001 => solid.Color.ToString(),
            ISolidColorBrush solid => $"{solid.Color} ({solid.Opacity:0.##})",
            LinearGradientBrush linear => $"Linear ({linear.GradientStops.Count} stops)",
            RadialGradientBrush radial => $"Radial ({radial.GradientStops.Count} stops)",
            ConicGradientBrush conic => $"Conic ({conic.GradientStops.Count} stops)",
            _ => value.GetType().Name,
        };
    }

    public static string FormatRelativePoint(RelativePoint point)
    {
        return point.Unit == RelativeUnit.Relative
            ? $"{point.Point.X * 100:0.##}%, {point.Point.Y * 100:0.##}%"
            : $"{point.Point.X:0.##}, {point.Point.Y:0.##}";
    }
}
