using System.Globalization;
using Avalonia.Controls.Templates;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using ClassicDiagnostics.Avalonia.Common;
using ClassicDiagnostics.Avalonia.Controls;
using ClassicDiagnostics.Avalonia.Inspection.Properties;

namespace ClassicDiagnostics.Avalonia.Views.Elements.Properties.Editors;

internal sealed class NumericPropertyEditorProvider : IPropertyEditorProvider
{
    private static readonly HashSet<Type> NumericTypes =
    [
        typeof(byte),
        typeof(sbyte),
        typeof(short),
        typeof(ushort),
        typeof(int),
        typeof(uint),
        typeof(long),
        typeof(ulong),
        typeof(float),
        typeof(double),
        typeof(decimal),
    ];

    public int Priority => 85;

    public bool CanEdit(PropertyEntry entry)
    {
        if (entry.Kind == PropertyEntryKind.InterfaceInfo)
        {
            return false;
        }

        var effective = Nullable.GetUnderlyingType(entry.DeclaredType) ?? entry.DeclaredType;
        return NumericTypes.Contains(effective);
    }

    public Control CreateInlineView(PropertyEditorContext context)
    {
        var entry = context.Entry;
        var underlying = Nullable.GetUnderlyingType(entry.DeclaredType);
        var effectiveType = underlying ?? entry.DeclaredType;

        var box = new CommitTextBox
        {
            Classes = { "dev-inline-input" },
            IsNumericStepEnabled = !entry.IsReadOnly,
            IsReadOnly = entry.IsReadOnly,
            PlaceholderText = underlying is not null ? "(null)" : string.Empty,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };

        void Sync()
        {
            box.CommittedText = FormatNumeric(entry.Value);
        }

        box.CommitRequested += (_, args) =>
        {
            if (entry.IsReadOnly)
            {
                args.IsCancelled = true;
                return;
            }

            if (string.IsNullOrWhiteSpace(args.Text))
            {
                if (underlying is not null)
                {
                    var (ok, err) = context.CommitValue(null);
                    args.IsCancelled = !ok;
                    InlineEditorLifecycle.ApplyErrorTooltip(box, err);
                    return;
                }

                args.IsCancelled = true;
                InlineEditorLifecycle.ApplyErrorTooltip(box, $"Value is required for {effectiveType.Name}.");
                return;
            }

            if (!TryParseNumeric(effectiveType, args.Text, out var parsed, out var parseError))
            {
                args.IsCancelled = true;
                InlineEditorLifecycle.ApplyErrorTooltip(box, parseError);
                return;
            }

            var (success, commitError) = context.CommitValue(parsed);
            args.IsCancelled = !success;
            InlineEditorLifecycle.ApplyErrorTooltip(box, commitError);
        };

        InlineEditorLifecycle.AttachEntrySync(box, entry, Sync);
        return box;
    }

    private static string FormatNumeric(object? value)
    {
        return value switch
        {
            null => string.Empty,
            double d when double.IsNaN(d) => "NaN",
            double d when double.IsPositiveInfinity(d) => "Infinity",
            double d when double.IsNegativeInfinity(d) => "-Infinity",
            double d => d.ToString("0.####", CultureInfo.InvariantCulture),
            float f when float.IsNaN(f) => "NaN",
            float f when float.IsPositiveInfinity(f) => "Infinity",
            float f when float.IsNegativeInfinity(f) => "-Infinity",
            float f => f.ToString("0.####", CultureInfo.InvariantCulture),
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? string.Empty,
        };
    }

    private static bool TryParseNumeric(Type effectiveType, string text, out object? value, out string? error)
    {
        value = null;
        error = null;
        var trimmed = text.Trim();

        try
        {
            if (effectiveType == typeof(double))
            {
                value = TypeInstantiationCatalog.ParseDouble(trimmed);
                return true;
            }

            if (effectiveType == typeof(float))
            {
                value = (float)TypeInstantiationCatalog.ParseDouble(trimmed);
                return true;
            }

            if (effectiveType == typeof(decimal))
            {
                value = decimal.Parse(trimmed, NumberStyles.Number, CultureInfo.InvariantCulture);
                return true;
            }

            if (effectiveType == typeof(int))
            {
                value = int.Parse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture);
                return true;
            }

            if (effectiveType == typeof(long))
            {
                value = long.Parse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture);
                return true;
            }

            if (effectiveType == typeof(uint))
            {
                value = uint.Parse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture);
                return true;
            }

            if (effectiveType == typeof(ulong))
            {
                value = ulong.Parse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture);
                return true;
            }

            if (effectiveType == typeof(short))
            {
                value = short.Parse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture);
                return true;
            }

            if (effectiveType == typeof(ushort))
            {
                value = ushort.Parse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture);
                return true;
            }

            if (effectiveType == typeof(byte))
            {
                value = byte.Parse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture);
                return true;
            }

            if (effectiveType == typeof(sbyte))
            {
                value = sbyte.Parse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture);
                return true;
            }

            error = $"Unsupported numeric type {effectiveType.Name}.";
            return false;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }
}

internal sealed class StringAndUriPropertyEditorProvider : IPropertyEditorProvider
{
    public int Priority => 80;

    public bool CanEdit(PropertyEntry entry)
    {
        if (entry.Kind == PropertyEntryKind.InterfaceInfo)
        {
            return false;
        }

        return entry.DeclaredType == typeof(string) ||
            entry.DeclaredType == typeof(Uri) ||
            (entry.DeclaredType == typeof(object) && entry.Value is string or Uri);
    }

    public Control CreateInlineView(PropertyEditorContext context)
    {
        var entry = context.Entry;
        var isUri = entry.DeclaredType == typeof(Uri) || entry.Value is Uri;

        var box = new CommitTextBox
        {
            Classes = { "dev-inline-input" },
            IsReadOnly = entry.IsReadOnly,
            PlaceholderText = "(null)",
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 3,
        };

        var expandBtn = new Button
        {
            Classes = { "dev-icon-btn" },
            Width = 20,
            Height = 20,
            Content = new DevIcon { Kind = DevIconKind.Dots, Size = 11 },
        };
        ToolTip.SetTip(expandBtn, "Inspect / edit full text");

        void Sync()
        {
            var raw = entry.Value switch
            {
                null => null,
                Uri uri => uri.OriginalString,
                _ => entry.Value.ToString(),
            };

            var isLongOrMultiline = raw is not null && (raw.Length > 60 || raw.Contains('\n'));
            expandBtn.IsVisible = isLongOrMultiline;
            box.CommittedText = raw?.Replace("\r\n", " ↵ ", StringComparison.Ordinal).Replace("\n", " ↵ ", StringComparison.Ordinal);
        }

        expandBtn.Click += (_, _) =>
        {
            var raw = entry.Value switch
            {
                null => string.Empty,
                Uri uri => uri.OriginalString,
                _ => entry.Value.ToString() ?? string.Empty,
            };

            var editor = new TextBox
            {
                Text = raw,
                AcceptsReturn = !isUri,
                TextWrapping = TextWrapping.Wrap,
                IsReadOnly = entry.IsReadOnly,
                MaxHeight = 240,
                Width = 360,
                FontSize = 11.5,
            };

            var lineCount = raw.Split('\n').Length;
            var meta = new TextBlock
            {
                Classes = { "muted" },
                FontSize = 10.5,
                VerticalAlignment = VerticalAlignment.Center,
                Text = $"{raw.Length} chars · {lineCount} line{(lineCount == 1 ? string.Empty : "s")}",
            };

            var copyBtn = new Button
            {
                Classes = { "dev-small-btn" },
                Content = "Copy",
            };
            copyBtn.Click += (_, _) =>
            {
                if (context.Explorer.ClipboardProvider?.Invoke() is { } clipboard && !string.IsNullOrEmpty(editor.Text))
                {
                    clipboard.SetTextAsync(editor.Text).Detach("Failed to copy text value.");
                }
            };

            var actions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 4,
                Children = { copyBtn },
            };

            var flyout = new Flyout { Placement = PlacementMode.BottomEdgeAlignedRight };

            if (!entry.IsReadOnly)
            {
                var applyBtn = new Button
                {
                    Classes = { "dev-small-btn" },
                    Content = "Apply",
                };
                applyBtn.Click += (_, _) =>
                {
                    if (isUri)
                    {
                        if (string.IsNullOrEmpty(editor.Text))
                        {
                            context.CommitValue(null);
                            flyout.Hide();
                            return;
                        }

                        if (!Uri.TryCreate(editor.Text, UriKind.RelativeOrAbsolute, out var parsedUri))
                        {
                            InlineEditorLifecycle.ApplyErrorTooltip(editor, "Invalid URI.");
                            return;
                        }

                        context.CommitValue(parsedUri);
                        flyout.Hide();
                        return;
                    }

                    context.CommitValue(editor.Text);
                    flyout.Hide();
                };
                actions.Children.Add(applyBtn);
            }

            var footer = new DockPanel { LastChildFill = false };
            DockPanel.SetDock(meta, Dock.Left);
            DockPanel.SetDock(actions, Dock.Right);
            footer.Children.Add(meta);
            footer.Children.Add(actions);

            flyout.Content = new StackPanel
            {
                Spacing = 6,
                Children = { editor, footer },
            };
            flyout.ShowAt(expandBtn);
        };

        box.CommitRequested += (_, args) =>
        {
            if (entry.IsReadOnly)
            {
                args.IsCancelled = true;
                return;
            }

            if (isUri)
            {
                if (string.IsNullOrEmpty(args.Text))
                {
                    var (ok, err) = context.CommitValue(null);
                    args.IsCancelled = !ok;
                    InlineEditorLifecycle.ApplyErrorTooltip(box, err);
                    return;
                }

                if (!Uri.TryCreate(args.Text, UriKind.RelativeOrAbsolute, out var uri))
                {
                    args.IsCancelled = true;
                    InlineEditorLifecycle.ApplyErrorTooltip(box, "Invalid URI.");
                    return;
                }

                var (success, commitErr) = context.CommitValue(uri);
                args.IsCancelled = !success;
                InlineEditorLifecycle.ApplyErrorTooltip(box, commitErr);
                return;
            }

            var (strOk, strErr) = context.CommitValue(args.Text);
            args.IsCancelled = !strOk;
            InlineEditorLifecycle.ApplyErrorTooltip(box, strErr);
        };

        Grid.SetColumn(box, 0);
        Grid.SetColumn(expandBtn, 1);
        grid.Children.Add(box);
        grid.Children.Add(expandBtn);

        InlineEditorLifecycle.AttachEntrySync(grid, entry, Sync);
        return grid;
    }
}

internal sealed class StructVectorPropertyEditorProvider : IPropertyEditorProvider
{
    private static readonly HashSet<Type> SupportedTypes =
    [
        typeof(Thickness),
        typeof(CornerRadius),
        typeof(Point),
        typeof(Size),
        typeof(Vector),
        typeof(Rect),
        typeof(GridLength),
        typeof(TimeSpan),
        typeof(RelativePoint),
        typeof(Matrix),
    ];

    public int Priority => 75;

    public bool CanEdit(PropertyEntry entry)
    {
        if (entry.Kind == PropertyEntryKind.InterfaceInfo)
        {
            return false;
        }

        var effective = Nullable.GetUnderlyingType(entry.DeclaredType) ?? entry.DeclaredType;
        return SupportedTypes.Contains(effective);
    }

    public Control CreateInlineView(PropertyEditorContext context)
    {
        var entry = context.Entry;
        var underlying = Nullable.GetUnderlyingType(entry.DeclaredType);
        var effectiveType = underlying ?? entry.DeclaredType;

        var box = new CommitTextBox
        {
            Classes = { "dev-inline-input" },
            IsReadOnly = entry.IsReadOnly,
            PlaceholderText = underlying is not null ? "(null)" : string.Empty,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };

        void Sync()
        {
            box.CommittedText = entry.Value?.ToString();
        }

        box.CommitRequested += (_, args) =>
        {
            if (entry.IsReadOnly)
            {
                args.IsCancelled = true;
                return;
            }

            if (string.IsNullOrWhiteSpace(args.Text) && underlying is not null)
            {
                var (ok, err) = context.CommitValue(null);
                args.IsCancelled = !ok;
                InlineEditorLifecycle.ApplyErrorTooltip(box, err);
                return;
            }

            if (!TypeInstantiationCatalog.TryCreateFromText(effectiveType, args.Text, out var parsed, out var parseErr))
            {
                args.IsCancelled = true;
                InlineEditorLifecycle.ApplyErrorTooltip(box, parseErr);
                return;
            }

            var (success, commitErr) = context.CommitValue(parsed);
            args.IsCancelled = !success;
            InlineEditorLifecycle.ApplyErrorTooltip(box, commitErr);
        };

        InlineEditorLifecycle.AttachEntrySync(box, entry, Sync);

        if (effectiveType != typeof(Thickness) && effectiveType != typeof(CornerRadius))
        {
            return box;
        }

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 3,
        };
        Grid.SetColumn(box, 0);
        grid.Children.Add(box);

        var flyoutBtn = new Button
        {
            Classes = { "dev-icon-btn" },
            Width = 20,
            Height = 20,
            IsEnabled = !entry.IsReadOnly,
            Content = new DevIcon { Kind = DevIconKind.Sliders, Size = 11 },
        };
        ToolTip.SetTip(flyoutBtn, effectiveType == typeof(Thickness) ? "Edit Left/Top/Right/Bottom" : "Edit corner radii");
        flyoutBtn.Click += (_, _) => ShowFourFieldFlyout(flyoutBtn, effectiveType, context);

        Grid.SetColumn(flyoutBtn, 1);
        grid.Children.Add(flyoutBtn);
        return grid;
    }

    private static void ShowFourFieldFlyout(Control anchor, Type effectiveType, PropertyEditorContext context)
    {
        var entry = context.Entry;
        var isThickness = effectiveType == typeof(Thickness);

        double a = 0, b = 0, c = 0, d = 0;
        if (isThickness && entry.Value is Thickness t)
        {
            a = t.Left;
            b = t.Top;
            c = t.Right;
            d = t.Bottom;
        }
        else if (!isThickness && entry.Value is CornerRadius r)
        {
            a = r.TopLeft;
            b = r.TopRight;
            c = r.BottomRight;
            d = r.BottomLeft;
        }

        var uniform = new CheckBox
        {
            Content = "Uniform",
            FontSize = 11,
            IsChecked = Math.Abs(a - b) < 0.0001 && Math.Abs(b - c) < 0.0001 && Math.Abs(c - d) < 0.0001,
        };

        var labels = isThickness
            ? new[] { "Left", "Top", "Right", "Bottom" }
            : new[] { "TopLeft", "TopRight", "BottomRight", "BottomLeft" };
        var values = new[] { a, b, c, d };
        var boxes = new CommitTextBox[4];

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,64,Auto,64"),
            RowDefinitions = new RowDefinitions("Auto,Auto"),
            ColumnSpacing = 6,
            RowSpacing = 4,
        };

        void ApplyFromBoxes(int changedIndex)
        {
            var next = new double[4];
            for (var i = 0; i < 4; i++)
            {
                if (!double.TryParse(boxes[i].Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
                {
                    return;
                }

                next[i] = parsed;
            }

            if (uniform.IsChecked == true && changedIndex >= 0)
            {
                var u = next[changedIndex];
                for (var i = 0; i < 4; i++)
                {
                    next[i] = u;
                    boxes[i].CommittedText = u.ToString("0.###", CultureInfo.InvariantCulture);
                }
            }

            object result = isThickness
                ? new Thickness(next[0], next[1], next[2], next[3])
                : new CornerRadius(next[0], next[1], next[2], next[3]);
            context.CommitValue(result);
        }

        for (var i = 0; i < 4; i++)
        {
            var idx = i;
            var row = i / 2;
            var colBase = (i % 2) * 2;
            var lbl = new TextBlock
            {
                Classes = { "muted" },
                Text = labels[i],
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetRow(lbl, row);
            Grid.SetColumn(lbl, colBase);
            grid.Children.Add(lbl);

            var tb = new CommitTextBox
            {
                Classes = { "dev-inline-input" },
                IsNumericStepEnabled = true,
                CommittedText = values[i].ToString("0.###", CultureInfo.InvariantCulture),
            };
            tb.CommitRequested += (_, args) =>
            {
                if (!double.TryParse(args.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double _))
                {
                    args.IsCancelled = true;
                    return;
                }

                tb.Text = args.Text;
                ApplyFromBoxes(idx);
            };
            boxes[i] = tb;
            Grid.SetRow(tb, row);
            Grid.SetColumn(tb, colBase + 1);
            grid.Children.Add(tb);
        }

        var panel = new StackPanel { Spacing = 6 };
        panel.Children.Add(uniform);
        panel.Children.Add(grid);

        var flyout = new Flyout
        {
            Placement = PlacementMode.BottomEdgeAlignedRight,
            Content = panel,
        };
        flyout.ShowAt(anchor);
    }
}

internal sealed class FontFamilyPropertyEditorProvider : IPropertyEditorProvider
{
    private static IReadOnlyList<string>? _cachedFonts;

    public int Priority => 70;

    public bool CanEdit(PropertyEntry entry)
    {
        if (entry.Kind == PropertyEntryKind.InterfaceInfo)
        {
            return false;
        }

        var effective = Nullable.GetUnderlyingType(entry.DeclaredType) ?? entry.DeclaredType;
        return effective == typeof(FontFamily);
    }

    public Control CreateInlineView(PropertyEditorContext context)
    {
        var entry = context.Entry;
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 3,
        };

        var box = new CommitTextBox
        {
            Classes = { "dev-inline-input" },
            IsReadOnly = entry.IsReadOnly,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        void Sync() => box.CommittedText = (entry.Value as FontFamily)?.Name ?? entry.Value?.ToString();

        box.CommitRequested += (_, args) =>
        {
            if (entry.IsReadOnly)
            {
                args.IsCancelled = true;
                return;
            }

            try
            {
                var next = string.IsNullOrWhiteSpace(args.Text) ? FontFamily.Default : FontFamily.Parse(args.Text);
                var (ok, err) = context.CommitValue(next);
                args.IsCancelled = !ok;
                InlineEditorLifecycle.ApplyErrorTooltip(box, err);
            }
            catch (Exception ex)
            {
                args.IsCancelled = true;
                InlineEditorLifecycle.ApplyErrorTooltip(box, ex.Message);
            }
        };

        var pickerBtn = new Button
        {
            Classes = { "dev-icon-btn" },
            Width = 20,
            Height = 20,
            IsEnabled = !entry.IsReadOnly,
            Content = new DevIcon { Kind = DevIconKind.ChevronDown, Size = 11 },
        };
        ToolTip.SetTip(pickerBtn, "Choose system font");
        pickerBtn.Click += (_, _) =>
        {
            var fonts = GetSystemFontNames();
            var list = new ListBox
            {
                Classes = { "dev-prop-list" },
                ItemsSource = fonts,
                MaxHeight = 240,
                MinWidth = 200,
                ItemTemplate = new FuncDataTemplate<string>((name, _) => new TextBlock
                {
                    Text = name,
                    FontSize = 11.5,
                    Padding = new Thickness(6, 3),
                }),
            };

            var flyout = new Flyout
            {
                Placement = PlacementMode.BottomEdgeAlignedRight,
                Content = list,
            };

            list.SelectionChanged += (_, _) =>
            {
                if (list.SelectedItem is string fontName)
                {
                    context.CommitValue(new FontFamily(fontName));
                    flyout.Hide();
                }
            };

            flyout.ShowAt(pickerBtn);
        };

        Grid.SetColumn(box, 0);
        Grid.SetColumn(pickerBtn, 1);
        grid.Children.Add(box);
        grid.Children.Add(pickerBtn);

        InlineEditorLifecycle.AttachEntrySync(grid, entry, Sync);
        return grid;
    }

    private static IReadOnlyList<string> GetSystemFontNames()
    {
        if (_cachedFonts is not null)
        {
            return _cachedFonts;
        }

        try
        {
            _cachedFonts = FontManager.Current.SystemFonts
                .Select(f => f.Name)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch
        {
            _cachedFonts = [];
        }

        return _cachedFonts;
    }
}

internal sealed class CursorPropertyEditorProvider : IPropertyEditorProvider
{
    private static readonly object DefaultSentinel = new();

    public int Priority => 65;

    public bool CanEdit(PropertyEntry entry)
    {
        if (entry.Kind == PropertyEntryKind.InterfaceInfo)
        {
            return false;
        }

        var effective = Nullable.GetUnderlyingType(entry.DeclaredType) ?? entry.DeclaredType;
        return effective == typeof(Cursor);
    }

    public Control CreateInlineView(PropertyEditorContext context)
    {
        var entry = context.Entry;
        var items = new List<object> { DefaultSentinel };
        foreach (var cursorType in Enum.GetValues<StandardCursorType>())
        {
            items.Add(cursorType);
        }

        var combo = new ComboBox
        {
            Classes = { "dev-inline-combo" },
            ItemsSource = items,
            IsEnabled = !entry.IsReadOnly,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemTemplate = new FuncDataTemplate<object>((item, _) => new TextBlock
            {
                Text = ReferenceEquals(item, DefaultSentinel) ? "(default)" : item.ToString() ?? string.Empty,
                FontSize = 11.5,
            }),
        };

        var isSyncing = false;
        void Sync()
        {
            isSyncing = true;
            try
            {
                if (entry.Value is Cursor cursor && Enum.TryParse<StandardCursorType>(cursor.ToString(), out var parsed))
                {
                    combo.SelectedItem = parsed;
                }
                else
                {
                    combo.SelectedItem = DefaultSentinel;
                }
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

            var nextCursor = ReferenceEquals(selected, DefaultSentinel)
                ? null
                : new Cursor((StandardCursorType)selected);
            var (ok, err) = context.CommitValue(nextCursor);
            InlineEditorLifecycle.ApplyErrorTooltip(combo, err);
            if (!ok)
            {
                Sync();
            }
        };

        InlineEditorLifecycle.AttachEntrySync(combo, entry, Sync);
        return combo;
    }
}
