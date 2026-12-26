using Avalonia.Controls.Shapes;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Inspection.Properties;
using Path = Avalonia.Controls.Shapes.Path;

namespace OpenDevTools.Avalonia.Views.Elements.Properties.Editors;

internal static class InlineEditorLifecycle
{
    public static void AttachEntrySync(Control control, PropertyEntry entry, Action syncAction)
    {
        PropertyChangedEventHandler handler = (_, e) =>
        {
            if (e.PropertyName is nameof(PropertyEntry.Value) or nameof(PropertyEntry.SummaryText) or nameof(PropertyEntry.ErrorMessage))
            {
                syncAction();
            }
        };

        var isSubscribed = false;

        void Subscribe()
        {
            if (!isSubscribed)
            {
                entry.PropertyChanged += handler;
                isSubscribed = true;
            }
        }

        void Unsubscribe()
        {
            if (isSubscribed)
            {
                entry.PropertyChanged -= handler;
                isSubscribed = false;
            }
        }

        control.AttachedToVisualTree += (_, _) =>
        {
            Subscribe();
            syncAction();
        };
        control.DetachedFromVisualTree += (_, _) => Unsubscribe();

        // Only subscribe while attached to prevent leaks on discarded pre-attach editors;
        // still sync immediately for non-attached unit tests.
        if (control.IsAttachedToVisualTree())
        {
            Subscribe();
        }

        syncAction();
    }

    public static void ApplyErrorTooltip(Control control, string? error)
    {
        if (!string.IsNullOrEmpty(error))
        {
            ToolTip.SetTip(control, error);
            DataValidationErrors.SetError(control, new FormatException(error));
        }
        else
        {
            DataValidationErrors.ClearErrors(control);
            ToolTip.SetTip(control, null);
        }
    }
}

internal sealed class DefaultObjectSummaryEditorProvider : IPropertyEditorProvider
{
    public int Priority => int.MinValue;

    public bool SupportsEmbeddedInlineEdit => false;

    public bool CanEdit(PropertyEntry entry) => true;

    public Control CreateInlineEditor(PropertyEditorContext context)
    {
        var entry = context.Entry;
        var panel = new DockPanel
        {
            LastChildFill = true,
            VerticalAlignment = VerticalAlignment.Center,
        };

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
        swatch[!Border.BorderBrushProperty] = swatch.GetResourceObservable("DevBorderHoverBrush").ToBinding();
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
}

internal sealed class BoolPropertyEditorProvider : IPropertyEditorProvider
{
    public int Priority => 100;

    public bool CanEdit(PropertyEntry entry)
    {
        var type = entry.DeclaredType;
        var effective = Nullable.GetUnderlyingType(type) ?? type;
        return effective == typeof(bool) && entry.Kind != PropertyEntryKind.InterfaceInfo;
    }

    public Control CreateInlineEditor(PropertyEditorContext context)
    {
        var entry = context.Entry;
        var isNullable = Nullable.GetUnderlyingType(entry.DeclaredType) is not null;
        var checkBox = new CheckBox
        {
            IsThreeState = isNullable,
            IsEnabled = !entry.IsReadOnly,
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = 11.5,
        };

        var isSyncing = false;
        void SyncFromEntry()
        {
            isSyncing = true;
            try
            {
                checkBox.IsChecked = entry.Value as bool?;
                checkBox.Content = entry.Value switch
                {
                    true => "True",
                    false => "False",
                    _ => "(null)",
                };
            }
            finally
            {
                isSyncing = false;
            }
        }

        checkBox.IsCheckedChanged += (_, _) =>
        {
            if (isSyncing || entry.IsReadOnly)
            {
                return;
            }

            object? nextValue = isNullable ? checkBox.IsChecked : checkBox.IsChecked == true;
            var (success, _) = context.CommitValue(nextValue);
            if (!success)
            {
                SyncFromEntry();
            }
        };

        InlineEditorLifecycle.AttachEntrySync(checkBox, entry, SyncFromEntry);
        return checkBox;
    }
}

internal sealed class EnumPropertyEditorProvider : IPropertyEditorProvider
{
    private static readonly object NullSentinel = new();

    public int Priority => 90;

    public bool CanEdit(PropertyEntry entry)
    {
        if (entry.Kind == PropertyEntryKind.InterfaceInfo)
        {
            return false;
        }

        var effective = Nullable.GetUnderlyingType(entry.DeclaredType) ?? entry.DeclaredType;
        return effective.IsEnum && !effective.IsDefined(typeof(FlagsAttribute), inherit: false);
    }

    public Control CreateInlineEditor(PropertyEditorContext context)
    {
        var entry = context.Entry;
        var underlying = Nullable.GetUnderlyingType(entry.DeclaredType);
        var enumType = underlying ?? entry.DeclaredType;
        var isNullable = underlying is not null;

        var items = new List<object>();
        if (isNullable)
        {
            items.Add(NullSentinel);
        }

        foreach (var value in Enum.GetValues(enumType))
        {
            items.Add(value);
        }

        var combo = new ComboBox
        {
            Classes = { "dev-inline-combo" },
            ItemsSource = items,
            IsEnabled = !entry.IsReadOnly,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemTemplate = new FuncDataTemplate<object?>((item, _) => new TextBlock
            {
                Text = item is null ? string.Empty
                    : ReferenceEquals(item, NullSentinel) ? "(null)"
                    : item.ToString() ?? string.Empty,
                FontSize = 11.5,
            }),
        };

        var isSyncing = false;
        object? customEnumValue = null;

        void SyncFromEntry()
        {
            isSyncing = true;
            try
            {
                var current = entry.Value;
                if (current is null)
                {
                    combo.SelectedItem = isNullable ? NullSentinel : null;
                    return;
                }

                if (!items.Contains(current))
                {
                    if (customEnumValue is not null)
                    {
                        items.Remove(customEnumValue);
                    }

                    customEnumValue = current;
                    items.Add(current);
                    combo.ItemsSource = null;
                    combo.ItemsSource = items;
                }

                combo.SelectedItem = current;
            }
            finally
            {
                isSyncing = false;
            }
        }

        combo.SelectionChanged += (_, _) =>
        {
            if (isSyncing || entry.IsReadOnly || combo.SelectedItem is not { } selected)
            {
                return;
            }

            var nextValue = ReferenceEquals(selected, NullSentinel) ? null : selected;
            var (success, error) = context.CommitValue(nextValue);
            InlineEditorLifecycle.ApplyErrorTooltip(combo, error);
            if (!success)
            {
                SyncFromEntry();
            }
        };

        InlineEditorLifecycle.AttachEntrySync(combo, entry, SyncFromEntry);
        return combo;
    }
}

internal sealed class FlagsEnumPropertyEditorProvider : IPropertyEditorProvider
{
    public int Priority => 95;

    public bool CanEdit(PropertyEntry entry)
    {
        if (entry.Kind == PropertyEntryKind.InterfaceInfo)
        {
            return false;
        }

        var effective = Nullable.GetUnderlyingType(entry.DeclaredType) ?? entry.DeclaredType;
        return effective.IsEnum && effective.IsDefined(typeof(FlagsAttribute), inherit: false);
    }

    public Control CreateInlineEditor(PropertyEditorContext context)
    {
        var entry = context.Entry;
        var underlying = Nullable.GetUnderlyingType(entry.DeclaredType);
        var enumType = underlying ?? entry.DeclaredType;

        var label = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };

        var chevron = new Path
        {
            Width = 8,
            Height = 4,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Data = Geometry.Parse("F1 M 301.14,-189.041L 311.57,-189.041L 306.355,-182.942L 301.14,-189.041 Z"),
            Stretch = Stretch.Uniform,
            [!Shape.FillProperty] = new DynamicResourceExtension("DevChevronBrush"),
        };

        var chevronSlot = new Border
        {
            Classes = { "dev-picker-chevron-slot" },
            Child = chevron,
        };

        var contentGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
        };
        Grid.SetColumn(label, 0);
        Grid.SetColumn(chevronSlot, 1);
        contentGrid.Children.Add(label);
        contentGrid.Children.Add(chevronSlot);

        var button = new Button
        {
            Classes = { "dev-inline-picker" },
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            IsEnabled = !entry.IsReadOnly,
            Content = contentGrid,
        };

        void SyncLabel()
        {
            label.Text = entry.Value?.ToString() ?? "(null)";
            ToolTip.SetTip(button, $"{label.Text}\nClick to toggle flags");
        }

        button.Click += (_, _) =>
        {
            var session = new PropertyEditSession(context);
            var panel = new StackPanel { Spacing = 4, MinWidth = 196 };
            var checkBoxes = new List<(CheckBox Box, ulong Bits)>();
            var isUpdating = false;

            static ulong ToUInt64Flags(object rawValue)
            {
                var rawUnderlying = Enum.GetUnderlyingType(rawValue.GetType());
                return rawUnderlying == typeof(sbyte) ||
                       rawUnderlying == typeof(short) ||
                       rawUnderlying == typeof(int) ||
                       rawUnderlying == typeof(long)
                    ? unchecked((ulong)Convert.ToInt64(rawValue, CultureInfo.InvariantCulture))
                    : Convert.ToUInt64(rawValue, CultureInfo.InvariantCulture);
            }

            ulong ReadCurrentBits()
            {
                return entry.Value is { } v ? ToUInt64Flags(v) : 0UL;
            }

            void SyncCheckBoxes()
            {
                isUpdating = true;
                try
                {
                    var activeBits = ReadCurrentBits();
                    foreach (var (cb, bits) in checkBoxes)
                    {
                        cb.IsChecked = (activeBits & bits) == bits;
                    }
                }
                finally
                {
                    isUpdating = false;
                }
            }

            void WriteBits(ulong bits)
            {
                var typed = ConvertToEnum(enumType, bits);
                session.Commit(typed);
                SyncCheckBoxes();
            }

            var currentBits = ReadCurrentBits();
            foreach (var raw in Enum.GetValues(enumType))
            {
                var bits = ToUInt64Flags(raw);
                if (bits == 0)
                {
                    continue;
                }

                var cb = new CheckBox
                {
                    Content = raw.ToString(),
                    IsChecked = (currentBits & bits) == bits,
                    FontSize = 11.5,
                };
                cb.IsCheckedChanged += (_, _) =>
                {
                    if (isUpdating)
                    {
                        return;
                    }

                    var next = ReadCurrentBits();
                    next = cb.IsChecked == true ? next | bits : next & ~bits;
                    WriteBits(next);
                };
                checkBoxes.Add((cb, bits));
                panel.Children.Add(cb);
            }

            var actions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 4,
                Margin = new Thickness(0, 4, 0, 0),
            };

            var clearButton = new Button
            {
                Classes = { "dev-small-btn" },
                Content = "Clear All",
            };
            clearButton.Click += (_, _) => WriteBits(0UL);
            actions.Children.Add(clearButton);

            if (underlying is not null)
            {
                var nullButton = new Button
                {
                    Classes = { "dev-small-btn" },
                    Content = "Set (null)",
                };
                nullButton.Click += (_, _) =>
                {
                    session.Commit(null);
                    SyncCheckBoxes();
                };
                actions.Children.Add(nullButton);
            }

            var revertButton = new Button
            {
                Classes = { "dev-small-btn" },
                Content = "Revert",
                Command = session.RevertCommand,
            };
            session.Reverted += (_, _) => SyncCheckBoxes();
            actions.Children.Add(revertButton);

            panel.Children.Add(actions);

            SpecializedEditorHelpers.ShowInspectorPopover(
                button,
                entry,
                panel,
                defaultDockedWidth: 250,
                minDetachedSize: new Size(220, 88),
                placement: PlacementMode.BottomEdgeAlignedLeft,
                useScrollableBody: true,
                maxDockedHeight: 320);
        };

        InlineEditorLifecycle.AttachEntrySync(button, entry, SyncLabel);
        return button;
    }

    private static object ConvertToEnum(Type enumType, ulong bits)
    {
        var underlying = Enum.GetUnderlyingType(enumType);
        object numeric = underlying == typeof(byte) ? (byte)bits :
            underlying == typeof(sbyte) ? (sbyte)bits :
            underlying == typeof(short) ? (short)bits :
            underlying == typeof(ushort) ? (ushort)bits :
            underlying == typeof(int) ? (int)bits :
            underlying == typeof(uint) ? (uint)bits :
            underlying == typeof(long) ? (long)bits :
            bits;
        return Enum.ToObject(enumType, numeric);
    }
}
