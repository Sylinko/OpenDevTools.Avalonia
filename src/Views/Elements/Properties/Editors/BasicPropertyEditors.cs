using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using ClassicDiagnostics.Avalonia.Controls;
using ClassicDiagnostics.Avalonia.Inspection.Properties;

namespace ClassicDiagnostics.Avalonia.Views.Elements.Properties.Editors;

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

        // Also sync immediately for non-attached unit tests.
        Subscribe();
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

    public bool CanEdit(PropertyEntry entry) => true;

    public Control CreateInlineView(PropertyEditorContext context)
    {
        var entry = context.Entry;
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 5,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var swatch = new Border
        {
            Width = 11,
            Height = 11,
            CornerRadius = new CornerRadius(2),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
            IsVisible = entry.HasColorPreview,
            Background = entry.ColorPreviewBrush,
        };
        swatch[!Border.BorderBrushProperty] = swatch.GetResourceObservable("DevBorderHoverBrush").ToBinding();

        var text = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            FontSize = 11.5,
            Text = entry.SummaryText,
            Opacity = entry.IsUnset ? 0.65 : 1.0,
        };
        ToolTipAssist.SetShowWhenTrimmed(text, true);
        ToolTipAssist.SetTrimmedTip(text, entry.ValueToolTip);

        panel.Children.Add(swatch);
        panel.Children.Add(text);

        InlineEditorLifecycle.AttachEntrySync(panel, entry, () =>
        {
            swatch.IsVisible = entry.HasColorPreview;
            swatch.Background = entry.ColorPreviewBrush;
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

    public Control CreateInlineView(PropertyEditorContext context)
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

    public Control CreateInlineView(PropertyEditorContext context)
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
            ItemTemplate = new FuncDataTemplate<object>((item, _) => new TextBlock
            {
                Text = ReferenceEquals(item, NullSentinel) ? "(null)" : item.ToString() ?? string.Empty,
                FontSize = 11.5,
            }),
        };

        var isSyncing = false;
        void SyncFromEntry()
        {
            isSyncing = true;
            try
            {
                combo.SelectedItem = entry.Value ?? (isNullable ? NullSentinel : null);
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

    public Control CreateInlineView(PropertyEditorContext context)
    {
        var entry = context.Entry;
        var underlying = Nullable.GetUnderlyingType(entry.DeclaredType);
        var enumType = underlying ?? entry.DeclaredType;

        var label = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            FontSize = 11.5,
        };

        var button = new Button
        {
            Classes = { "dev-small-btn" },
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            IsEnabled = !entry.IsReadOnly,
            Content = label,
        };

        void SyncLabel()
        {
            label.Text = entry.Value?.ToString() ?? "(null)";
            ToolTip.SetTip(button, $"{label.Text}\nClick to toggle flags");
        }

        button.Click += (_, _) =>
        {
            var panel = new StackPanel { Spacing = 4, MinWidth = 180 };
            var checkBoxes = new List<(CheckBox Box, ulong Bits)>();
            var isUpdating = false;

            ulong ReadCurrentBits()
            {
                return entry.Value is { } v ? Convert.ToUInt64(v) : 0UL;
            }

            void WriteBits(ulong bits)
            {
                var typed = ConvertToEnum(enumType, bits);
                context.CommitValue(typed);
            }

            var currentBits = ReadCurrentBits();
            foreach (var raw in Enum.GetValues(enumType))
            {
                var bits = Convert.ToUInt64(raw);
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

            var clearButton = new Button
            {
                Classes = { "dev-small-btn" },
                Content = "Clear All",
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 4, 0, 0),
            };
            clearButton.Click += (_, _) =>
            {
                isUpdating = true;
                try
                {
                    WriteBits(0UL);
                    foreach (var (cb, _) in checkBoxes)
                    {
                        cb.IsChecked = false;
                    }
                }
                finally
                {
                    isUpdating = false;
                }
            };
            panel.Children.Add(clearButton);

            var flyout = new Flyout
            {
                Placement = PlacementMode.BottomEdgeAlignedLeft,
                Content = new ScrollViewer { MaxHeight = 260, Content = panel },
            };
            flyout.ShowAt(button);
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
