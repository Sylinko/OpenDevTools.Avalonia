using Avalonia.Controls.Templates;
using Avalonia.Layout;
using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Inspection.Properties;

namespace OpenDevTools.Avalonia.Views.Elements.Properties.Editors;

internal sealed class PolymorphicTypeSwitcherEditorProvider : IPropertyEditorProvider
{
    public int Priority => -1000;

    public bool SupportsEmbeddedInlineEdit => false;

    public bool CanEdit(PropertyEntry entry)
    {
        if (entry.IsReadOnly || entry.Kind == PropertyEntryKind.InterfaceInfo)
        {
            return false;
        }

        if (PropertyEntry.IsLeafValueType(entry.DeclaredType))
        {
            return false;
        }

        return TypeInstantiationCatalog.GetOptionsFor(entry.DeclaredType).Count > 0;
    }

    public Control CreateInlineEditor(PropertyEditorContext context)
    {
        var entry = context.Entry;
        var panel = new DockPanel
        {
            LastChildFill = true,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var switchBtn = new Button
        {
            Classes = { "dev-icon-btn", "dev-row-icon-btn" },
            Margin = new Thickness(4, 0, 1, 0),
            Content = new DevIcon { Kind = DevIconKind.Edit },
        };
        ToolTip.SetTip(switchBtn, "Change instance type / instantiate");
        switchBtn.Click += (_, _) =>
        {
            var flyout = new Flyout
            {
                Placement = PlacementMode.BottomEdgeAlignedRight,
            };
            flyout.Content = BuildSwitcherContent(context, flyout.Hide);
            flyout.ShowAt(switchBtn);
        };
        DockPanel.SetDock(switchBtn, Dock.Right);

        var swatch = new Border
        {
            Width = 11,
            Height = 11,
            CornerRadius = new CornerRadius(2),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center,
            IsVisible = entry.HasColorPreview,
            Background = entry.ColorPreviewBrush,
        };
        swatch.Bind(Border.BorderBrushProperty, swatch.GetResourceObservable("DevBorderHoverBrush"));
        DockPanel.SetDock(swatch, Dock.Left);

        var text = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            FontSize = 11.5,
            Text = entry.SummaryText,
            Opacity = entry.IsUnset ? 0.65 : 1.0,
            Margin = entry.HasColorPreview ? default : new Thickness(6, 0, 0, 0),
        };
        ToolTipAssist.SetShowWhenTrimmed(text, true);
        ToolTipAssist.SetTrimmedTip(text, entry.ValueToolTip);

        panel.Children.Add(switchBtn);
        panel.Children.Add(swatch);
        panel.Children.Add(text);

        InlineEditorLifecycle.AttachEntrySync(panel, entry, () =>
        {
            swatch.IsVisible = entry.HasColorPreview;
            swatch.Background = entry.ColorPreviewBrush;
            text.Margin = entry.HasColorPreview ? default : new Thickness(6, 0, 0, 0);
            text.Text = entry.SummaryText;
            text.Opacity = entry.IsUnset ? 0.65 : 1.0;
            ToolTipAssist.SetTrimmedTip(text, entry.ValueToolTip);
        });

        return panel;
    }

    public Control CreateFlyoutEditor(PropertyEditorContext context)
    {
        return BuildSwitcherContent(context, null);
    }

    private static Control BuildSwitcherContent(PropertyEditorContext context, Action? closeFlyout)
    {
        var session = new PropertyEditSession(context);
        var entry = context.Entry;
        var allOptions = TypeInstantiationCatalog.GetOptionsFor(entry.DeclaredType);
        var entries = new List<SwitcherChoice> { new("(null)", null) };
        entries.AddRange(allOptions.Select(o => new SwitcherChoice(o.DisplayName, o)));

        var root = new StackPanel { Width = 240, Spacing = 6 };
        var filterBox = new FilterTextBox { PlaceholderText = "Filter types..." };
        var itemsControl = new ItemsControl
        {
            ItemsSource = entries,
            ItemTemplate = new FuncDataTemplate<SwitcherChoice?>((choice, _) =>
            {
                if (choice is null)
                {
                    return null;
                }

                var btn = new Button
                {
                    Classes = { "dev-small-btn" },
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    Background = Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    Padding = new Thickness(6, 3),
                    Content = new TextBlock
                    {
                        Text = choice.Label,
                        FontSize = 11.5,
                        Opacity = choice.Option is null ? 0.7 : 1.0,
                    },
                };
                btn.Click += (_, _) =>
                {
                    object? nextValue;
                    try
                    {
                        nextValue = choice.Option?.Factory();
                    }
                    catch (Exception ex)
                    {
                        var message = $"Failed to create '{choice.Label}': {(ex.InnerException ?? ex).Message}";
                        DataValidationErrors.SetError(btn, new InvalidOperationException(message));
                        ToolTip.SetTip(btn, message);
                        return;
                    }

                    session.Commit(nextValue);
                    closeFlyout?.Invoke();
                };
                return btn;
            }),
        };

        var scroller = new ScrollViewer
        {
            MaxHeight = 220,
            Content = itemsControl,
        };

        filterBox.PropertyChanged += (_, e) =>
        {
            if (e.Property != TextBox.TextProperty)
            {
                return;
            }

            var term = filterBox.Text?.Trim() ?? string.Empty;
            itemsControl.ItemsSource = string.IsNullOrEmpty(term)
                ? entries
                : entries.Where(c => c.Label.Contains(term, StringComparison.OrdinalIgnoreCase)).ToList();
        };

        var footer = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 4,
        };
        var revertBtn = new Button
        {
            Classes = { "dev-small-btn" },
            Content = "Revert",
            Command = session.RevertCommand,
        };
        footer.Children.Add(revertBtn);

        root.Children.Add(filterBox);
        root.Children.Add(scroller);
        root.Children.Add(footer);
        return root;
    }

    private sealed record SwitcherChoice(string Label, InstantiableTypeOption? Option);
}
