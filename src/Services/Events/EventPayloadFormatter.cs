using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using Avalonia.Controls.Primitives;

namespace OpenDevTools.Avalonia.Services.Events;

internal readonly record struct EventPayloadSnapshot(string? Summary, Point? Position, Vector? WheelDelta);

internal static class EventPayloadFormatter
{
    private const int MaxTextLength = 40;
    private const int MaxFallbackLength = 60;
    private const int MaxScalarProperties = 4;
    private const int MaxMemberChainDepth = 4;

    [ThreadStatic]
    private static bool s_isFormatting;

    private static readonly ConcurrentDictionary<Type, Func<RoutedEventArgs, string?>> FallbackCache = new();

    private static readonly HashSet<Type> SafeScalarTypes =
    [
        typeof(bool),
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
        typeof(char),
        typeof(string),
        typeof(Guid),
        typeof(TimeSpan),
        typeof(DateTime),
        typeof(DateTimeOffset),
        typeof(Point),
        typeof(Size),
        typeof(Rect),
        typeof(Vector),
        typeof(Thickness),
        typeof(CornerRadius),
        typeof(Color),
    ];

    public static EventPayloadSnapshot Extract(RoutedEventArgs args, object? source)
    {
        if (s_isFormatting)
        {
            return default;
        }

        s_isFormatting = true;
        try
        {
            var relativeTo = source as Visual;
            return args switch
            {
                PointerWheelEventArgs wheel => ExtractPointerWheel(wheel, relativeTo),
                PointerPressedEventArgs pressed => ExtractPointerPressed(pressed, relativeTo),
                PointerReleasedEventArgs released => ExtractPointerReleased(released, relativeTo),
                PointerCaptureLostEventArgs captureLost => ExtractPointerCaptureLost(captureLost),
                PointerEventArgs pointer => ExtractPointer(pointer, relativeTo),
                KeyEventArgs key => ExtractKey(key, source),
                TextInputEventArgs text => ExtractTextInput(text, source),
                TextChangedEventArgs => default,
                TextChangingEventArgs => default,
                TemplateAppliedEventArgs => default,
                FocusChangedEventArgs focus => ExtractFocusChanged(focus),
                TappedEventArgs tapped => ExtractTapped(tapped, relativeTo),
                ContextRequestedEventArgs contextRequested => ExtractContextRequested(contextRequested, relativeTo),
                HoldingRoutedEventArgs holding => ExtractHolding(holding),
                PinchEventArgs pinch => ExtractPinch(pinch),
                ScrollGestureEventArgs scroll => new EventPayloadSnapshot(
                    $"Δ({FormatNumber(scroll.Delta.X)}, {FormatNumber(scroll.Delta.Y)})",
                    null,
                    scroll.Delta),
                DragEventArgs drag => ExtractDrag(drag, relativeTo),
                VectorEventArgs vector => new EventPayloadSnapshot(
                    $"({FormatNumber(vector.Vector.X)}, {FormatNumber(vector.Vector.Y)})",
                    null,
                    null),
                SizeChangedEventArgs size => new EventPayloadSnapshot(
                    $"{FormatSize(size.PreviousSize)} → {FormatSize(size.NewSize)}",
                    null,
                    null),
                ScrollChangedEventArgs scrollChanged => ExtractScrollChanged(scrollChanged),
                RangeBaseValueChangedEventArgs range => new EventPayloadSnapshot(
                    $"{FormatNumber(range.OldValue)} → {FormatNumber(range.NewValue)}",
                    null,
                    null),
                RequestBringIntoViewEventArgs bringIntoView => ExtractBringIntoView(bringIntoView),
                SelectionChangedEventArgs selection => new EventPayloadSnapshot(
                    $"+{selection.AddedItems.Count} / -{selection.RemovedItems.Count}",
                    null,
                    null),
                _ => ExtractFallback(args),
            };
        }
        catch
        {
            return default;
        }
        finally
        {
            s_isFormatting = false;
        }
    }

    public static string FormatCoalescedSummary(
        RoutedEvent routedEvent,
        int repeatCount,
        Point? firstPos,
        Point? lastPos,
        Vector? accumulatedWheelDelta,
        string? lastSummary)
    {
        _ = repeatCount;

        if (ReferenceEquals(routedEvent, InputElement.PointerWheelChangedEvent) && accumulatedWheelDelta is { } wheelDelta)
        {
            var text = $"Δ({FormatNumber(wheelDelta.X)}, {FormatNumber(wheelDelta.Y)})";
            if (lastPos is { } pos)
            {
                text += $" @ ({FormatCoord(pos.X)}, {FormatCoord(pos.Y)})";
            }

            return text;
        }

        if (ReferenceEquals(routedEvent, InputElement.PointerMovedEvent) && firstPos is { } start && lastPos is { } end)
        {
            return $"({FormatCoord(start.X)},{FormatCoord(start.Y)}) → ({FormatCoord(end.X)},{FormatCoord(end.Y)})";
        }

        return lastSummary ?? string.Empty;
    }

    private static EventPayloadSnapshot ExtractPointerWheel(PointerWheelEventArgs wheel, Visual? relativeTo)
    {
        var pos = TryGetPosition(wheel, relativeTo);
        var parts = new StringBuilder();
        parts.Append("Δ(");
        parts.Append(FormatNumber(wheel.Delta.X));
        parts.Append(", ");
        parts.Append(FormatNumber(wheel.Delta.Y));
        parts.Append(')');
        AppendPosition(parts, pos);
        AppendModifiers(parts, wheel.KeyModifiers);
        return new EventPayloadSnapshot(parts.ToString(), pos, wheel.Delta);
    }

    private static EventPayloadSnapshot ExtractPointerPressed(PointerPressedEventArgs pressed, Visual? relativeTo)
    {
        var pos = TryGetPosition(pressed, relativeTo);
        var parts = new StringBuilder();
        var button = TryGetMouseButton(pressed, relativeTo);
        if (button != MouseButton.None)
        {
            parts.Append(button);
        }

        if (pressed.ClickCount > 1)
        {
            if (parts.Length > 0)
            {
                parts.Append(' ');
            }

            parts.Append('×');
            parts.Append(pressed.ClickCount);
        }

        AppendPointerTypeIfNonMouse(parts, pressed.Pointer.Type);
        AppendPosition(parts, pos);
        AppendModifiers(parts, pressed.KeyModifiers);
        return new EventPayloadSnapshot(parts.Length > 0 ? parts.ToString() : null, pos, null);
    }

    private static EventPayloadSnapshot ExtractPointerReleased(PointerReleasedEventArgs released, Visual? relativeTo)
    {
        var pos = TryGetPosition(released, relativeTo);
        var parts = new StringBuilder();
        if (released.InitialPressMouseButton != MouseButton.None)
        {
            parts.Append(released.InitialPressMouseButton);
        }

        AppendPointerTypeIfNonMouse(parts, released.Pointer.Type);
        AppendPosition(parts, pos);
        AppendModifiers(parts, released.KeyModifiers);
        return new EventPayloadSnapshot(parts.Length > 0 ? parts.ToString() : null, pos, null);
    }

    private static EventPayloadSnapshot ExtractPointer(PointerEventArgs pointer, Visual? relativeTo)
    {
        var pos = TryGetPosition(pointer, relativeTo);
        var parts = new StringBuilder();
        AppendPointerTypeIfNonMouse(parts, pointer.Pointer.Type);
        AppendPosition(parts, pos, prependSeparator: parts.Length > 0);
        AppendModifiers(parts, pointer.KeyModifiers);
        return new EventPayloadSnapshot(parts.Length > 0 ? parts.ToString() : null, pos, null);
    }

    private static bool IsPasswordInput(object? source)
    {
        if (source is TextBox { PasswordChar: not '\0' })
        {
            return true;
        }

        return source is Visual visual &&
               visual.GetSelfAndVisualAncestors().OfType<TextBox>().Any(static tb => tb.PasswordChar != '\0');
    }

    private static EventPayloadSnapshot ExtractKey(KeyEventArgs key, object? source)
    {
        if (IsPasswordInput(source) &&
            key.Key is not (Key.Tab or Key.Enter or Key.Escape or
                Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or
                Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin))
        {
            return new EventPayloadSnapshot("<redacted>", null, null);
        }

        var parts = new StringBuilder();
        if (key.KeyModifiers != KeyModifiers.None)
        {
            parts.Append(FormatModifiers(key.KeyModifiers));
            parts.Append('+');
        }

        if (key.Key != Key.None)
        {
            parts.Append(key.Key);
        }
        else if (key.PhysicalKey != PhysicalKey.None)
        {
            parts.Append(key.PhysicalKey);
        }
        else
        {
            parts.Append("None");
        }

        return new EventPayloadSnapshot(parts.ToString(), null, null);
    }

    private static EventPayloadSnapshot ExtractTextInput(TextInputEventArgs text, object? source)
    {
        if (IsPasswordInput(source))
        {
            return new EventPayloadSnapshot("<redacted>", null, null);
        }

        if (string.IsNullOrEmpty(text.Text))
        {
            return new EventPayloadSnapshot("\"\"", null, null);
        }

        var builder = new StringBuilder(Math.Min(text.Text.Length, MaxTextLength) + 4);
        builder.Append('"');
        var truncated = false;
        foreach (var ch in text.Text)
        {
            if (builder.Length - 1 >= MaxTextLength)
            {
                truncated = true;
                break;
            }

            switch (ch)
            {
                case '\r':
                    builder.Append("\\r");
                    break;
                case '\n':
                    builder.Append("\\n");
                    break;
                case '\t':
                    builder.Append("\\t");
                    break;
                case '"':
                    builder.Append("\\\"");
                    break;
                case '\\':
                    builder.Append(@"\\");
                    break;
                default:
                    if (char.IsControl(ch))
                    {
                        builder.Append("\\u");
                        builder.Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        builder.Append(ch);
                    }

                    break;
            }
        }

        if (truncated)
        {
            builder.Append('…');
        }

        builder.Append('"');
        return new EventPayloadSnapshot(builder.ToString(), null, null);
    }

    private static EventPayloadSnapshot ExtractFocusChanged(FocusChangedEventArgs focus)
    {
        var parts = new StringBuilder();
        parts.Append(focus.NavigationMethod);
        AppendModifiers(parts, focus.KeyModifiers);
        return new EventPayloadSnapshot(parts.ToString(), null, null);
    }

    private static EventPayloadSnapshot ExtractHolding(HoldingRoutedEventArgs holding)
    {
        var parts = new StringBuilder();
        parts.Append(holding.HoldingState);
        AppendPointerTypeIfNonMouse(parts, holding.PointerType);
        AppendPosition(parts, holding.Position);
        return new EventPayloadSnapshot(parts.ToString(), holding.Position, null);
    }

    private static EventPayloadSnapshot ExtractPinch(PinchEventArgs pinch)
    {
        var summary = $"scale={FormatNumber(pinch.Scale)} @ ({FormatCoord(pinch.ScaleOrigin.X)}, {FormatCoord(pinch.ScaleOrigin.Y)})";
        return new EventPayloadSnapshot(summary, pinch.ScaleOrigin, null);
    }

    private static EventPayloadSnapshot ExtractDrag(DragEventArgs drag, Visual? relativeTo)
    {
        var pos = relativeTo is not null ? TryGetDragPosition(drag, relativeTo) : null;
        var parts = new StringBuilder();
        parts.Append(drag.DragEffects);
        AppendPosition(parts, pos);
        AppendModifiers(parts, drag.KeyModifiers);
        return new EventPayloadSnapshot(parts.ToString(), pos, null);
    }

    private static EventPayloadSnapshot ExtractTapped(TappedEventArgs tapped, Visual? relativeTo)
    {
        Point? pos = null;
        try
        {
            pos = tapped.GetPosition(relativeTo);
        }
        catch
        {
            // Position may be unavailable for synthetic events without a visual root.
        }

        var parts = new StringBuilder();
        AppendPointerTypeIfNonMouse(parts, tapped.Pointer.Type);
        AppendPosition(parts, pos, prependSeparator: parts.Length > 0);
        return new EventPayloadSnapshot(parts.Length > 0 ? parts.ToString() : null, pos, null);
    }

    private static EventPayloadSnapshot ExtractContextRequested(ContextRequestedEventArgs contextRequested, Visual? relativeTo)
    {
        if (relativeTo is InputElement inputElement)
        {
            try
            {
                if (contextRequested.TryGetPosition(inputElement, out var pos))
                {
                    return new EventPayloadSnapshot($"@ ({FormatCoord(pos.X)}, {FormatCoord(pos.Y)})", pos, null);
                }
            }
            catch
            {
                // Ignore position lookup errors on detached visuals.
            }
        }

        return default;
    }

    private static EventPayloadSnapshot ExtractScrollChanged(ScrollChangedEventArgs scrollChanged)
    {
        var parts = new StringBuilder();
        AppendDeltaVector(parts, "ΔOffset", scrollChanged.OffsetDelta);
        AppendDeltaVector(parts, "ΔExtent", scrollChanged.ExtentDelta);
        AppendDeltaVector(parts, "ΔViewport", scrollChanged.ViewportDelta);
        return new EventPayloadSnapshot(parts.Length > 0 ? parts.ToString() : null, null, null);
    }

    private static EventPayloadSnapshot ExtractBringIntoView(RequestBringIntoViewEventArgs bringIntoView)
    {
        var rect = bringIntoView.TargetRect;
        if (rect == default)
        {
            return default;
        }

        var summary = $"Rect({FormatCoord(rect.X)}, {FormatCoord(rect.Y)}, {FormatCoord(rect.Width)}, {FormatCoord(rect.Height)})";
        return new EventPayloadSnapshot(summary, null, null);
    }

    private static EventPayloadSnapshot ExtractPointerCaptureLost(PointerCaptureLostEventArgs captureLost)
    {
        if (captureLost.Pointer.Type == PointerType.Mouse)
        {
            return default;
        }

        return new EventPayloadSnapshot(captureLost.Pointer.Type.ToString(), null, null);
    }

    private static EventPayloadSnapshot ExtractFallback(RoutedEventArgs args)
    {
        var type = args.GetType();
        if (type == typeof(RoutedEventArgs))
        {
            return default;
        }

        Func<RoutedEventArgs, string?> formatter;
        try
        {
            formatter = FallbackCache.GetOrAdd(type, BuildFallbackFormatter);
        }
        catch
        {
            FallbackCache[type] = static _ => null;
            return default;
        }

        string? summary;
        try
        {
            summary = formatter(args);
        }
        catch
        {
            // Trip the circuit breaker so throwing custom formatters do not spam first-chance exceptions.
            FallbackCache[type] = static _ => null;
            return default;
        }

        return string.IsNullOrEmpty(summary) ? default : new EventPayloadSnapshot(summary, null, null);
    }

    private static Func<RoutedEventArgs, string?> BuildFallbackFormatter(Type type)
    {
        // Tier 2: BCL [DebuggerDisplay("...")] safe subset.
        var debuggerDisplay = type.GetCustomAttribute<DebuggerDisplayAttribute>(inherit: true);
        if (!string.IsNullOrEmpty(debuggerDisplay?.Value) &&
            TryCompileDebuggerDisplay(type, debuggerDisplay.Value, out var displayFormatter) &&
            displayFormatter is not null)
        {
            return displayFormatter;
        }

        // Tier 3: explicit override of ToString() above RoutedEventArgs.
        var toStringMethod = type.GetMethod(nameof(ToString), Type.EmptyTypes);
        if (toStringMethod is not null &&
            toStringMethod.DeclaringType != typeof(object) &&
            toStringMethod.DeclaringType != typeof(RoutedEventArgs))
        {
            var fullName = type.FullName;
            var shortName = type.Name;
            return args =>
            {
                var raw = args.ToString();
                if (string.IsNullOrWhiteSpace(raw) ||
                    string.Equals(raw, fullName, StringComparison.Ordinal) ||
                    string.Equals(raw, shortName, StringComparison.Ordinal))
                {
                    return null;
                }

                return SanitizeAndTruncate(raw, MaxFallbackLength);
            };
        }

        // Tier 4: safe declared scalar/value properties on the subtype chain.
        var properties = CollectSafeScalarProperties(type);
        if (properties.Length > 0)
        {
            var disabledProperties = new bool[properties.Length];
            return args => FormatScalarProperties(args, properties, disabledProperties);
        }

        return static _ => null;
    }

    private static bool TryCompileDebuggerDisplay(
        Type rootType,
        string template,
        out Func<RoutedEventArgs, string?>? formatter)
    {
        formatter = null;
        var parts = new List<DebuggerDisplayPart>();
        var literal = new StringBuilder();
        var i = 0;

        while (i < template.Length)
        {
            var ch = template[i];
            if (ch == '\\' && i + 1 < template.Length && template[i + 1] is '{' or '}')
            {
                literal.Append(template[i + 1]);
                i += 2;
                continue;
            }

            if (ch == '{')
            {
                if (literal.Length > 0)
                {
                    parts.Add(DebuggerDisplayPart.FromLiteral(literal.ToString()));
                    literal.Clear();
                }

                var closeIndex = FindClosingBrace(template, i + 1);
                if (closeIndex < 0)
                {
                    return false;
                }

                var token = template.AsSpan(i + 1, closeIndex - i - 1);
                if (!TryParseDebuggerDisplayToken(rootType, token, out var memberPart))
                {
                    return false;
                }

                parts.Add(memberPart);
                i = closeIndex + 1;
                continue;
            }

            literal.Append(ch);
            i++;
        }

        if (literal.Length > 0)
        {
            parts.Add(DebuggerDisplayPart.FromLiteral(literal.ToString()));
        }

        if (parts.Count == 0)
        {
            return false;
        }

        var compiledParts = parts.ToArray();
        var disabledParts = new bool[compiledParts.Length];
        formatter = args =>
        {
            var builder = new StringBuilder(48);
            for (var p = 0; p < compiledParts.Length; p++)
            {
                ref readonly var part = ref compiledParts[p];
                if (part.Literal is not null)
                {
                    builder.Append(part.Literal);
                }
                else if (part.Getter is not null)
                {
                    if (disabledParts[p])
                    {
                        builder.Append('?');
                    }
                    else
                    {
                        try
                        {
                            var val = part.Getter(args);
                            builder.Append(FormatDebuggerValue(val, part.NoQuotes, part.UseHex));
                        }
                        catch
                        {
                            disabledParts[p] = true;
                            builder.Append('?');
                        }
                    }
                }

                if (builder.Length > MaxFallbackLength + 8)
                {
                    break;
                }
            }

            var raw = builder.ToString();
            return string.IsNullOrWhiteSpace(raw) ? null : SanitizeAndTruncate(raw, MaxFallbackLength);
        };

        return true;
    }

    private static int FindClosingBrace(string text, int startIndex)
    {
        var depth = 0;
        var inString = '\0';

        for (var i = startIndex; i < text.Length; i++)
        {
            var ch = text[i];
            if (inString != '\0')
            {
                if (ch == '\\' && i + 1 < text.Length)
                {
                    i++;
                    continue;
                }

                if (ch == inString)
                {
                    inString = '\0';
                }

                continue;
            }

            if (ch is '"' or '\'')
            {
                inString = ch;
            }
            else if (ch is '(' or '[')
            {
                depth++;
            }
            else if (ch is ')' or ']')
            {
                if (depth > 0)
                {
                    depth--;
                }
            }
            else if (ch == '}' && depth == 0)
            {
                return i;
            }
        }

        return -1;
    }

    private static bool TryParseDebuggerDisplayToken(
        Type rootType,
        ReadOnlySpan<char> token,
        out DebuggerDisplayPart part)
    {
        part = default;
        var segments = token.ToString().Split(',');
        if (segments.Length == 0)
        {
            return false;
        }

        var expr = segments[0].Trim();
        if (expr.Length == 0)
        {
            return false;
        }

        var noQuotes = false;
        var useHex = false;
        for (var i = 1; i < segments.Length; i++)
        {
            var spec = segments[i].Trim();
            if (spec.Equals("nq", StringComparison.OrdinalIgnoreCase))
            {
                noQuotes = true;
            }
            else if (spec.Equals("h", StringComparison.OrdinalIgnoreCase) || spec.Equals("x", StringComparison.OrdinalIgnoreCase))
            {
                useHex = true;
            }
            else if (spec.Equals("d", StringComparison.OrdinalIgnoreCase) ||
                     spec.Equals("nse", StringComparison.OrdinalIgnoreCase) ||
                     spec.Equals("ac", StringComparison.OrdinalIgnoreCase) ||
                     spec.Equals("raw", StringComparison.OrdinalIgnoreCase) ||
                     spec.Equals("results", StringComparison.OrdinalIgnoreCase))
            {
                // Accepted standard IDE debugger flags requiring no extra formatting logic.
            }
            else
            {
                return false;
            }
        }

        if (!TryBuildMemberChainGetter(rootType, expr, out var getter) || getter is null)
        {
            return false;
        }

        part = DebuggerDisplayPart.FromMember(getter, noQuotes, useHex);
        return true;
    }

    private static bool TryBuildMemberChainGetter(
        Type rootType,
        string expression,
        out Func<object, object?>? getter)
    {
        getter = null;
        var chainNames = expression.Split('.');
        if (chainNames.Length > MaxMemberChainDepth)
        {
            return false;
        }

        var accessors = new Func<object, object?>[chainNames.Length];
        var currentType = rootType;

        for (var i = 0; i < chainNames.Length; i++)
        {
            var rawName = chainNames[i].Trim();
            var isMethodCall = rawName.EndsWith("()", StringComparison.Ordinal);
            var memberName = isMethodCall ? rawName[..^2].Trim() : rawName;
            if (!IsValidIdentifier(memberName))
            {
                return false;
            }

            if (isMethodCall)
            {
                var method = FindInstanceMethod(currentType, memberName);
                if (method is null || method.ReturnType == typeof(void) || method.ReturnType.IsByRefLike || method.ReturnType.IsByRef)
                {
                    return false;
                }

                accessors[i] = target => method.Invoke(target, null);
                currentType = method.ReturnType;
                continue;
            }

            var property = FindInstanceProperty(currentType, memberName);
            if (property is not null)
            {
                if (property.PropertyType.IsByRefLike || property.PropertyType.IsByRef)
                {
                    return false;
                }

                accessors[i] = property.GetValue;
                currentType = property.PropertyType;
                continue;
            }

            var field = FindInstanceField(currentType, memberName);
            if (field is not null)
            {
                if (field.FieldType.IsByRefLike || field.FieldType.IsByRef)
                {
                    return false;
                }

                accessors[i] = field.GetValue;
                currentType = field.FieldType;
                continue;
            }

            return false;
        }

        getter = target =>
        {
            var current = (object?)target;
            foreach (var accessor in accessors)
            {
                if (current is null)
                {
                    return null;
                }

                current = accessor(current);
            }

            return current;
        };

        return true;
    }

    private static bool IsValidIdentifier(string name)
    {
        if (name.Length == 0 || !(char.IsLetter(name[0]) || name[0] == '_'))
        {
            return false;
        }

        for (var i = 1; i < name.Length; i++)
        {
            var ch = name[i];
            if (!char.IsLetterOrDigit(ch) && ch != '_')
            {
                return false;
            }
        }

        return true;
    }

    private static PropertyInfo? FindInstanceProperty(Type type, string name)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        for (var current = type; current is not null; current = current.BaseType)
        {
            var props = current.GetProperties(flags);
            foreach (var prop in props)
            {
                if (string.Equals(prop.Name, name, StringComparison.Ordinal) &&
                    prop.CanRead &&
                    prop.GetIndexParameters().Length == 0)
                {
                    return prop;
                }
            }
        }

        return null;
    }

    private static FieldInfo? FindInstanceField(Type type, string name)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        for (var current = type; current is not null; current = current.BaseType)
        {
            var field = current.GetField(name, flags);
            if (field is not null)
            {
                return field;
            }
        }

        return null;
    }

    private static MethodInfo? FindInstanceMethod(Type type, string name)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        for (var current = type; current is not null; current = current.BaseType)
        {
            var method = current.GetMethod(name, flags, binder: null, Type.EmptyTypes, modifiers: null);
            if (method is not null && !method.IsGenericMethodDefinition)
            {
                return method;
            }
        }

        return null;
    }

    private static PropertyInfo[] CollectSafeScalarProperties(Type type)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var collected = new List<PropertyInfo>();

        for (var current = type; current is not null && current != typeof(RoutedEventArgs) && current != typeof(EventArgs) && current != typeof(object); current = current.BaseType)
        {
            var props = current.GetProperties(flags);
            foreach (var prop in props)
            {
                if (!prop.CanRead || prop.GetMethod?.IsPublic != true || prop.GetIndexParameters().Length > 0)
                {
                    continue;
                }

                if (prop.PropertyType.IsByRefLike || !IsSafeScalarType(prop.PropertyType) || !seen.Add(prop.Name))
                {
                    continue;
                }

                collected.Add(prop);
            }
        }

        return [.. collected];
    }

    private static bool IsSafeScalarType(Type type)
    {
        var unwrapped = Nullable.GetUnderlyingType(type) ?? type;
        return unwrapped.IsEnum || SafeScalarTypes.Contains(unwrapped);
    }

    private static string? FormatScalarProperties(RoutedEventArgs args, PropertyInfo[] properties, bool[] disabledProperties)
    {
        var builder = new StringBuilder();
        var written = 0;

        for (var i = 0; i < properties.Length && written < MaxScalarProperties; i++)
        {
            if (disabledProperties[i])
            {
                continue;
            }

            var prop = properties[i];
            object? value;
            try
            {
                value = prop.GetValue(args);
            }
            catch
            {
                disabledProperties[i] = true;
                continue;
            }

            if (value is null)
            {
                continue;
            }

            if (written > 0)
            {
                builder.Append(", ");
            }

            builder.Append(prop.Name);
            builder.Append('=');
            builder.Append(FormatScalarValue(value));
            written++;

            if (builder.Length >= MaxFallbackLength)
            {
                break;
            }
        }

        return written == 0 ? null : SanitizeAndTruncate(builder.ToString(), MaxFallbackLength);
    }

    private static string FormatDebuggerValue(object? value, bool noQuotes, bool useHex)
    {
        if (value is null)
        {
            return "null";
        }

        if (value is string text)
        {
            var sanitized = SanitizeAndTruncate(text, MaxFallbackLength);
            return noQuotes ? sanitized : $"\"{sanitized}\"";
        }

        if (value is char ch)
        {
            var charText = FormatControlChar(ch);
            return noQuotes ? charText : $"'{charText}'";
        }

        if (value is bool b)
        {
            return b ? "true" : "false";
        }

        if (useHex)
        {
            var hex = value switch
            {
                byte v => $"0x{v.ToString("x", CultureInfo.InvariantCulture)}",
                sbyte v => $"0x{v.ToString("x", CultureInfo.InvariantCulture)}",
                short v => $"0x{v.ToString("x", CultureInfo.InvariantCulture)}",
                ushort v => $"0x{v.ToString("x", CultureInfo.InvariantCulture)}",
                int v => $"0x{v.ToString("x", CultureInfo.InvariantCulture)}",
                uint v => $"0x{v.ToString("x", CultureInfo.InvariantCulture)}",
                long v => $"0x{v.ToString("x", CultureInfo.InvariantCulture)}",
                ulong v => $"0x{v.ToString("x", CultureInfo.InvariantCulture)}",
                _ => null,
            };

            if (hex is not null)
            {
                return hex;
            }
        }

        return value is IFormattable formattable
            ? formattable.ToString(null, CultureInfo.InvariantCulture)
            : value.ToString() ?? string.Empty;
    }

    private static string FormatScalarValue(object value)
    {
        return value switch
        {
            string s => $"\"{SanitizeAndTruncate(s, 20)}\"",
            char c => $"'{FormatControlChar(c)}'",
            bool b => b ? "True" : "False",
            Size size => FormatSize(size),
            Point pt => $"({FormatCoord(pt.X)}, {FormatCoord(pt.Y)})",
            Vector vec => $"({FormatNumber(vec.X)}, {FormatNumber(vec.Y)})",
            Rect r => $"Rect({FormatCoord(r.X)}, {FormatCoord(r.Y)}, {FormatCoord(r.Width)}, {FormatCoord(r.Height)})",
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? string.Empty,
        };
    }

    private static string SanitizeAndTruncate(string text, int maxLength)
    {
        if (string.IsNullOrEmpty(text) || maxLength <= 0)
        {
            return string.Empty;
        }

        var needsSanitize = false;
        if (text.Length <= maxLength)
        {
            foreach (var ch in text)
            {
                if (ch is '\r' or '\n' or '\t' || char.IsControl(ch))
                {
                    needsSanitize = true;
                    break;
                }
            }

            if (!needsSanitize)
            {
                return text;
            }
        }

        var limit = Math.Max(0, maxLength - 1);
        var builder = new StringBuilder(Math.Min(text.Length, maxLength) + 4);
        var truncated = false;

        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (builder.Length >= maxLength)
            {
                truncated = true;
                break;
            }

            switch (ch)
            {
                case '\r':
                    if (builder.Length + 2 > maxLength)
                    {
                        truncated = true;
                        break;
                    }

                    builder.Append("\\r");
                    break;
                case '\n':
                    if (builder.Length + 2 > maxLength)
                    {
                        truncated = true;
                        break;
                    }

                    builder.Append("\\n");
                    break;
                case '\t':
                    if (builder.Length + 2 > maxLength)
                    {
                        truncated = true;
                        break;
                    }

                    builder.Append("\\t");
                    break;
                default:
                    if (char.IsControl(ch))
                    {
                        if (builder.Length + 6 > maxLength)
                        {
                            truncated = true;
                            break;
                        }

                        builder.Append("\\u");
                        builder.Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        if (char.IsHighSurrogate(ch) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                        {
                            if (builder.Length + 2 > maxLength)
                            {
                                truncated = true;
                                break;
                            }

                            builder.Append(ch);
                            builder.Append(text[++i]);
                        }
                        else
                        {
                            builder.Append(ch);
                        }
                    }

                    break;
            }

            if (truncated)
            {
                break;
            }
        }

        if (!truncated)
        {
            return builder.ToString();
        }

        while (builder.Length > limit && builder.Length > 0)
        {
            builder.Length--;
        }

        if (builder.Length > 0 && char.IsHighSurrogate(builder[^1]))
        {
            builder.Length--;
        }

        builder.Append('…');
        return builder.ToString();
    }

    private static string FormatControlChar(char ch)
    {
        return ch switch
        {
            '\r' => "\\r",
            '\n' => "\\n",
            '\t' => "\\t",
            _ when char.IsControl(ch) => $"\\u{(int)ch:x4}",
            _ => ch.ToString(),
        };
    }

    private static void AppendDeltaVector(StringBuilder parts, string label, Vector delta)
    {
        if (Math.Abs(delta.X) < 0.01 && Math.Abs(delta.Y) < 0.01)
        {
            return;
        }

        if (parts.Length > 0)
        {
            parts.Append(", ");
        }

        parts.Append(label);
        parts.Append('(');
        parts.Append(FormatNumber(delta.X));
        parts.Append(", ");
        parts.Append(FormatNumber(delta.Y));
        parts.Append(')');
    }

    private static string FormatSize(Size size)
    {
        return $"{FormatCoord(size.Width)}×{FormatCoord(size.Height)}";
    }

    private readonly record struct DebuggerDisplayPart(
        string? Literal,
        Func<object, object?>? Getter,
        bool NoQuotes,
        bool UseHex)
    {
        public static DebuggerDisplayPart FromLiteral(string literal) => new(literal, null, false, false);

        public static DebuggerDisplayPart FromMember(Func<object, object?> getter, bool noQuotes, bool useHex) =>
            new(null, getter, noQuotes, useHex);
    }

    private static MouseButton TryGetMouseButton(PointerEventArgs args, Visual? relativeTo)
    {
        try
        {
            var props = args.GetCurrentPoint(relativeTo).Properties;
            return props.PointerUpdateKind switch
            {
                PointerUpdateKind.LeftButtonPressed or PointerUpdateKind.LeftButtonReleased => MouseButton.Left,
                PointerUpdateKind.RightButtonPressed or PointerUpdateKind.RightButtonReleased => MouseButton.Right,
                PointerUpdateKind.MiddleButtonPressed or PointerUpdateKind.MiddleButtonReleased => MouseButton.Middle,
                PointerUpdateKind.XButton1Pressed or PointerUpdateKind.XButton1Released => MouseButton.XButton1,
                PointerUpdateKind.XButton2Pressed or PointerUpdateKind.XButton2Released => MouseButton.XButton2,
                _ when props.IsLeftButtonPressed => MouseButton.Left,
                _ when props.IsRightButtonPressed => MouseButton.Right,
                _ when props.IsMiddleButtonPressed => MouseButton.Middle,
                _ when props.IsXButton1Pressed => MouseButton.XButton1,
                _ when props.IsXButton2Pressed => MouseButton.XButton2,
                _ => MouseButton.None,
            };
        }
        catch
        {
            return MouseButton.None;
        }
    }

    private static Point? TryGetPosition(PointerEventArgs args, Visual? relativeTo)
    {
        try
        {
            return args.GetPosition(relativeTo);
        }
        catch
        {
            return null;
        }
    }

    private static Point? TryGetDragPosition(DragEventArgs args, Visual relativeTo)
    {
        try
        {
            return args.GetPosition(relativeTo);
        }
        catch
        {
            return null;
        }
    }

    private static void AppendPointerTypeIfNonMouse(StringBuilder parts, PointerType pointerType)
    {
        if (pointerType == PointerType.Mouse)
        {
            return;
        }

        if (parts.Length > 0)
        {
            parts.Append(' ');
        }

        parts.Append(pointerType);
    }

    private static void AppendPosition(StringBuilder parts, Point? pos, bool prependSeparator = true)
    {
        if (pos is not { } point)
        {
            return;
        }

        if (prependSeparator && parts.Length > 0)
        {
            parts.Append(" @ ");
        }

        parts.Append('(');
        parts.Append(FormatCoord(point.X));
        parts.Append(", ");
        parts.Append(FormatCoord(point.Y));
        parts.Append(')');
    }

    private static void AppendModifiers(StringBuilder parts, KeyModifiers modifiers)
    {
        if (modifiers == KeyModifiers.None)
        {
            return;
        }

        if (parts.Length > 0)
        {
            parts.Append(" [");
            parts.Append(FormatModifiers(modifiers));
            parts.Append(']');
        }
        else
        {
            parts.Append(FormatModifiers(modifiers));
        }
    }

    private static string FormatModifiers(KeyModifiers modifiers)
    {
        var builder = new StringBuilder();
        if (modifiers.HasFlag(KeyModifiers.Control))
        {
            builder.Append("Ctrl");
        }

        if (modifiers.HasFlag(KeyModifiers.Shift))
        {
            if (builder.Length > 0)
            {
                builder.Append('+');
            }

            builder.Append("Shift");
        }

        if (modifiers.HasFlag(KeyModifiers.Alt))
        {
            if (builder.Length > 0)
            {
                builder.Append('+');
            }

            builder.Append("Alt");
        }

        if (modifiers.HasFlag(KeyModifiers.Meta))
        {
            if (builder.Length > 0)
            {
                builder.Append('+');
            }

            builder.Append("Meta");
        }

        return builder.ToString();
    }

    private static string FormatNumber(double value)
    {
        return value.ToString("0.##", CultureInfo.InvariantCulture);
    }

    private static string FormatCoord(double value)
    {
        return value.ToString("0", CultureInfo.InvariantCulture);
    }
}
