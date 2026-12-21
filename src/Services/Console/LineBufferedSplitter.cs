using System.Text;

namespace OpenDevTools.Avalonia.Services.Console;

/// <summary>
/// Thread-safe line splitter shared by stream-oriented log sources (<c>Trace</c> and <c>StdOut</c>).
/// Normalizes <c>\r\n</c>, standalone <c>\r</c>, cross-chunk <c>\r</c>+<c>\n</c>, <c>\n</c>,
/// and splits lines exceeding <paramref name="maxLineLength"/>.
/// </summary>
internal sealed class LineBufferedSplitter(int maxLineLength = 64 * 1024)
{
    private readonly Lock _lock = new();
    private readonly StringBuilder _buffer = new();
    private bool _pendingCr;

    public string? AppendChar(char value)
    {
        lock (_lock)
        {
            if (_pendingCr)
            {
                _pendingCr = false;
                if (value == '\n')
                {
                    return null;
                }
            }

            if (value == '\r')
            {
                _pendingCr = true;
                return DrainBuffer();
            }

            if (value == '\n')
            {
                return DrainBuffer();
            }

            string? overflow = null;
            if (_buffer.Length >= maxLineLength)
            {
                overflow = DrainBuffer();
            }

            _buffer.Append(value);
            return overflow;
        }
    }

    public List<string>? Append(ReadOnlySpan<char> chars, bool appendNewline = false)
    {
        List<string>? completedLines = null;
        lock (_lock)
        {
            foreach (var ch in chars)
            {
                if (_pendingCr)
                {
                    _pendingCr = false;
                    if (ch == '\n')
                    {
                        continue;
                    }
                }

                if (ch == '\r')
                {
                    _pendingCr = true;
                    (completedLines ??= []).Add(DrainBuffer());
                }
                else if (ch == '\n')
                {
                    (completedLines ??= []).Add(DrainBuffer());
                }
                else
                {
                    if (_buffer.Length >= maxLineLength)
                    {
                        (completedLines ??= []).Add(DrainBuffer());
                    }

                    _buffer.Append(ch);
                }
            }

            if (appendNewline)
            {
                _pendingCr = false;
                (completedLines ??= []).Add(DrainBuffer());
            }
        }

        return completedLines;
    }

    public string? FlushPending()
    {
        lock (_lock)
        {
            _pendingCr = false;
            return _buffer.Length > 0 ? DrainBuffer() : null;
        }
    }

    private string DrainBuffer()
    {
        var line = _buffer.ToString();
        _buffer.Clear();
        return line;
    }
}
