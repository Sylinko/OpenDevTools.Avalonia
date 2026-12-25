using Avalonia.Controls.Templates;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Inspection.Properties;

namespace OpenDevTools.Avalonia.Views.Elements.Properties.Editors;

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

    public Control CreateInlineEditor(PropertyEditorContext context)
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
                    if (ok)
                    {
                        Sync();
                    }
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
            if (success)
            {
                Sync();
            }
        };

        InlineEditorLifecycle.AttachEntrySync(box, entry, Sync);
        return box;
    }

    private static string FormatNumeric(object? value)
    {
        return value switch
        {
            null => string.Empty,
            double.NaN => "NaN",
            double d when double.IsPositiveInfinity(d) => "Infinity",
            double d when double.IsNegativeInfinity(d) => "-Infinity",
            double d => d.ToString("0.######", CultureInfo.InvariantCulture),
            float.NaN => "NaN",
            float f when float.IsPositiveInfinity(f) => "Infinity",
            float f when float.IsNegativeInfinity(f) => "-Infinity",
            float f => f.ToString("0.#####", CultureInfo.InvariantCulture),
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

    public Control CreateInlineEditor(PropertyEditorContext context)
    {
        var entry = context.Entry;
        var isUri = entry.DeclaredType == typeof(Uri) || entry.Value is Uri;

        var box = new CommitTextBox
        {
            Classes = { "dev-inline-input", "has-inner-btn" },
            IsReadOnly = entry.IsReadOnly,
            PlaceholderText = "(null)",
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };

        var expandBtn = new Button
        {
            Classes = { "dev-icon-btn", "dev-input-inline-btn" },
            Focusable = false,
            Content = new DevIcon { Kind = DevIconKind.Edit },
        };
        ToolTip.SetTip(expandBtn, "Edit full text");
        box.InnerRightContent = expandBtn;

        void Sync()
        {
            var raw = entry.Value switch
            {
                null => null,
                Uri uri => uri.OriginalString,
                _ => entry.Value.ToString(),
            };

            var isMultiline = raw is not null && (raw.Contains('\r') || raw.Contains('\n'));
            var isLongOrMultiline = raw is not null && (raw.Length > 60 || isMultiline);
            box.IsReadOnly = entry.IsReadOnly || isMultiline;
            ToolTip.SetTip(box, isMultiline ? new DevToolTipContent("Multi-line text", "Click the edit button to inspect in full") : null);
            expandBtn.IsVisible = !entry.IsReadOnly || isLongOrMultiline;
            box.CommittedText = raw?.Replace("\r\n", " ↵ ", StringComparison.Ordinal).Replace("\n", " ↵ ", StringComparison.Ordinal);
        }

        expandBtn.Click += (_, _) =>
        {
            var session = new PropertyEditSession(context);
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
                MinHeight = 64,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                FontSize = 11.5,
            };

            var lineCount = raw.Split('\n').Length;
            var meta = new TextBlock
            {
                Classes = { "muted" },
                FontSize = 10.5,
                VerticalAlignment = VerticalAlignment.Center,
                Text = $"{raw.Length} chars, {lineCount} line{(lineCount == 1 ? string.Empty : "s")}",
            };

            var copyBtn = new Button
            {
                Classes = { "dev-small-btn" },
                Content = "Copy",
            };
            copyBtn.Click += (_, _) =>
            {
                if ((context.Explorer?.ClipboardProvider ?? context.ClipboardProvider)?.Invoke() is { } clipboard && !string.IsNullOrEmpty(editor.Text))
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

            var closeHandle = new System.Runtime.CompilerServices.StrongBox<Action>();

            if (!entry.IsReadOnly)
            {
                var nullBtn = new Button
                {
                    Classes = { "dev-small-btn" },
                    Content = "Set (null)",
                };
                nullBtn.Click += (_, _) =>
                {
                    session.Commit(null);
                    editor.Text = string.Empty;
                };
                actions.Children.Add(nullBtn);

                var revertBtn = new Button
                {
                    Classes = { "dev-small-btn" },
                    Content = "Revert",
                    Command = session.RevertCommand,
                };
                session.Reverted += (_, _) =>
                {
                    editor.Text = session.OriginalValue switch
                    {
                        null => string.Empty,
                        Uri uri => uri.OriginalString,
                        _ => session.OriginalValue.ToString() ?? string.Empty,
                    };
                };
                actions.Children.Add(revertBtn);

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
                            session.Commit(null);
                            closeHandle.Value?.Invoke();
                            return;
                        }

                        if (!Uri.TryCreate(editor.Text, UriKind.RelativeOrAbsolute, out var parsedUri))
                        {
                            InlineEditorLifecycle.ApplyErrorTooltip(editor, "Invalid URI.");
                            return;
                        }

                        session.Commit(parsedUri);
                        closeHandle.Value?.Invoke();
                        return;
                    }

                    session.Commit(editor.Text);
                    closeHandle.Value?.Invoke();
                };
                actions.Children.Add(applyBtn);
            }

            var footer = new DockPanel { LastChildFill = false };
            DockPanel.SetDock(meta, Dock.Left);
            DockPanel.SetDock(actions, Dock.Right);
            footer.Children.Add(meta);
            footer.Children.Add(actions);

            var content = new StackPanel
            {
                Spacing = 6,
                Children = { editor, footer },
            };

            if (!entry.IsReadOnly && entry.DeclaredType == typeof(object))
            {
                var typeOptions = TypeInstantiationCatalog.GetOptionsFor(typeof(object));
                if (typeOptions.Count > 0)
                {
                    var switchBtn = new Button
                    {
                        Classes = { "dev-small-btn" },
                        Content = "Switch Type…",
                        HorizontalAlignment = HorizontalAlignment.Left,
                    };
                    var switcherHost = new ContentControl { IsVisible = false };
                    switchBtn.Click += (_, _) =>
                    {
                        if (!switcherHost.IsVisible)
                        {
                            switcherHost.Content = new PolymorphicTypeSwitcherEditorProvider().CreateFlyoutEditor(context);
                        }

                        switcherHost.IsVisible = !switcherHost.IsVisible;
                    };
                    content.Children.Add(switchBtn);
                    content.Children.Add(switcherHost);
                }
            }

            closeHandle.Value = SpecializedEditorHelpers.ShowInspectorPopover(
                expandBtn,
                entry,
                content,
                defaultDockedWidth: 384,
                minDetachedSize: new Size(300, 180));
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
                    if (ok)
                    {
                        Sync();
                    }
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
                if (success)
                {
                    Sync();
                }
                return;
            }

            var (strOk, strErr) = context.CommitValue(args.Text);
            args.IsCancelled = !strOk;
            InlineEditorLifecycle.ApplyErrorTooltip(box, strErr);
            if (strOk)
            {
                Sync();
            }
        };

        InlineEditorLifecycle.AttachEntrySync(box, entry, Sync);
        return box;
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

    public Control CreateInlineEditor(PropertyEditorContext context)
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
            if (success)
            {
                Sync();
            }
        };

        InlineEditorLifecycle.AttachEntrySync(box, entry, Sync);

        if (effectiveType != typeof(Thickness) && effectiveType != typeof(CornerRadius))
        {
            return box;
        }

        var flyoutBtn = new Button
        {
            Classes = { "dev-icon-btn", "dev-input-inline-btn" },
            Focusable = false,
            IsEnabled = !entry.IsReadOnly,
            Content = new DevIcon { Kind = DevIconKind.Edit },
        };
        ToolTip.SetTip(flyoutBtn, effectiveType == typeof(Thickness) ? "Edit Left/Top/Right/Bottom" : "Edit corner radii");
        flyoutBtn.Click += (_, _) => ShowFourFieldFlyout(flyoutBtn, effectiveType, context);

        box.Classes.Add("has-inner-btn");
        box.InnerRightContent = flyoutBtn;
        return box;
    }

    private static void ShowFourFieldFlyout(Control anchor, Type effectiveType, PropertyEditorContext context)
    {
        var session = new PropertyEditSession(context);
        var entry = context.Entry;
        var isNullable = Nullable.GetUnderlyingType(entry.DeclaredType) is not null;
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
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,*"),
            RowDefinitions = new RowDefinitions("Auto,Auto"),
            ColumnSpacing = 6,
            RowSpacing = 4,
        };

        void SyncBoxesFromEntry()
        {
            double va = 0, vb = 0, vc = 0, vd = 0;
            if (isThickness && entry.Value is Thickness tv)
            {
                va = tv.Left;
                vb = tv.Top;
                vc = tv.Right;
                vd = tv.Bottom;
            }
            else if (!isThickness && entry.Value is CornerRadius rv)
            {
                va = rv.TopLeft;
                vb = rv.TopRight;
                vc = rv.BottomRight;
                vd = rv.BottomLeft;
            }

            var arr = new[] { va, vb, vc, vd };
            for (var i = 0; i < 4; i++)
            {
                boxes[i].CommittedText = arr[i].ToString("0.###", CultureInfo.InvariantCulture);
            }
        }

        void ApplyFromBoxes(int changedIndex)
        {
            var next = new double[4];
            for (var i = 0; i < 4; i++)
            {
                if (!double.TryParse(boxes[i].Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ||
                    !double.IsFinite(parsed))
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
            session.Commit(result);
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
                if (!double.TryParse(args.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ||
                    !double.IsFinite(parsed))
                {
                    args.IsCancelled = true;
                    return;
                }

                tb.CommittedText = parsed.ToString("0.###", CultureInfo.InvariantCulture);
                ApplyFromBoxes(idx);
            };
            boxes[i] = tb;
            Grid.SetRow(tb, row);
            Grid.SetColumn(tb, colBase + 1);
            grid.Children.Add(tb);
        }

        var footer = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 4,
        };
        if (isNullable)
        {
            var nullBtn = new Button { Classes = { "dev-small-btn" }, Content = "Set (null)" };
            nullBtn.Click += (_, _) =>
            {
                session.Commit(null);
                SyncBoxesFromEntry();
            };
            footer.Children.Add(nullBtn);
        }

        var revertBtn = new Button
        {
            Classes = { "dev-small-btn" },
            Content = "Revert",
            Command = session.RevertCommand,
        };
        session.Reverted += (_, _) => SyncBoxesFromEntry();
        footer.Children.Add(revertBtn);

        var panel = new StackPanel { Spacing = 6 };
        panel.Children.Add(uniform);
        panel.Children.Add(grid);
        panel.Children.Add(footer);

        SpecializedEditorHelpers.ShowInspectorPopover(
            anchor,
            entry,
            panel,
            defaultDockedWidth: 280,
            minDetachedSize: new Size(240, 150));
    }
}

internal sealed class FontFamilyPropertyEditorProvider : IPropertyEditorProvider
{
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

    public Control CreateInlineEditor(PropertyEditorContext context)
    {
        var entry = context.Entry;
        var isNullable = Nullable.GetUnderlyingType(entry.DeclaredType) is not null;

        var picker = new FontFamilyPicker
        {
            IsEnabled = !entry.IsReadOnly,
            AllowNull = isNullable,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };

        var isSyncing = false;
        void Sync()
        {
            isSyncing = true;
            try
            {
                picker.SelectedFontFamily = entry.Value as FontFamily;
            }
            finally
            {
                isSyncing = false;
            }
        }

        picker.PropertyChanged += (_, e) =>
        {
            if (isSyncing || entry.IsReadOnly || e.Property != FontFamilyPicker.SelectedFontFamilyProperty)
            {
                return;
            }

            var next = picker.SelectedFontFamily;
            if (Equals(next, entry.Value))
            {
                return;
            }

            var (ok, err) = context.CommitValue(next);
            InlineEditorLifecycle.ApplyErrorTooltip(picker, err);
            if (!ok)
            {
                Sync();
            }
        };

        InlineEditorLifecycle.AttachEntrySync(picker, entry, Sync);
        return picker;
    }
}

internal sealed class CursorPropertyEditorProvider : IPropertyEditorProvider
{
    private static readonly object DefaultSentinel = new();
    private static readonly object CustomSentinel = new();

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

    public Control CreateInlineEditor(PropertyEditorContext context)
    {
        var entry = context.Entry;
        var items = new List<object> { DefaultSentinel };
        foreach (var cursorType in Enum.GetValues<StandardCursorType>())
        {
            items.Add(cursorType);
        }

        Cursor? preservedCustomCursor = null;

        var combo = new ComboBox
        {
            Classes = { "dev-inline-combo" },
            ItemsSource = items,
            IsEnabled = !entry.IsReadOnly,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemTemplate = new FuncDataTemplate<object?>((item, _) =>
            {
                var rowCursor = item switch
                {
                    StandardCursorType standardType => DevCursors.Get(standardType),
                    _ when ReferenceEquals(item, CustomSentinel) => preservedCustomCursor ?? Cursor.Default,
                    _ => Cursor.Default,
                };

                var label = item is null ? string.Empty
                    : ReferenceEquals(item, DefaultSentinel) ? "(default)"
                    : ReferenceEquals(item, CustomSentinel) ? "(custom)"
                    : item.ToString() ?? string.Empty;

                var dock = new DockPanel();
                if (item is not null)
                {
                    var previewBadge = new Border
                    {
                        Width = 22,
                        Height = 18,
                        CornerRadius = new CornerRadius(3),
                        BorderThickness = new Thickness(1),
                        Margin = new Thickness(0, 0, 6, 0),
                        VerticalAlignment = VerticalAlignment.Center,
                        Cursor = rowCursor,
                        [!Border.BackgroundProperty] = new DynamicResourceExtension("DevHeaderBrush"),
                        [!Border.BorderBrushProperty] = new DynamicResourceExtension("DevBorderBrush"),
                        Child = new DevIcon
                        {
                            Kind = DevIconKind.Eye,
                            Size = 11,
                            Opacity = 0.75,
                            HorizontalAlignment = HorizontalAlignment.Center,
                            VerticalAlignment = VerticalAlignment.Center,
                        },
                    };
                    ToolTip.SetTip(previewBadge, "Hover here to preview cursor");
                    DockPanel.SetDock(previewBadge, Dock.Left);
                    dock.Children.Add(previewBadge);
                }

                if (item is StandardCursorType.None)
                {
                    var hint = new TextBlock
                    {
                        Classes = { "muted" },
                        FontSize = 10,
                        Text = "(hidden)",
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(6, 0, 0, 0),
                    };
                    DockPanel.SetDock(hint, Dock.Right);
                    dock.Children.Add(hint);
                }

                dock.Children.Add(new TextBlock
                {
                    Text = label,
                    VerticalAlignment = VerticalAlignment.Center,
                });

                return new Border
                {
                    Background = Brushes.Transparent,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    Child = dock,
                };
            }),
        };

        var isSyncing = false;

        void Sync()
        {
            isSyncing = true;
            try
            {
                if (entry.Value is null)
                {
                    combo.SelectedItem = DefaultSentinel;
                }
                else if (entry.Value is Cursor cursor && Enum.TryParse<StandardCursorType>(cursor.ToString(), out var parsed))
                {
                    combo.SelectedItem = parsed;
                }
                else if (entry.Value is Cursor customCursor)
                {
                    preservedCustomCursor = customCursor;
                    if (!items.Contains(CustomSentinel))
                    {
                        items.Add(CustomSentinel);
                        combo.ItemsSource = null;
                        combo.ItemsSource = items;
                    }

                    combo.SelectedItem = CustomSentinel;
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

            Cursor? nextCursor = ReferenceEquals(selected, DefaultSentinel)
                ? null
                : ReferenceEquals(selected, CustomSentinel)
                    ? preservedCustomCursor
                    : DevCursors.Get((StandardCursorType)selected);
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
