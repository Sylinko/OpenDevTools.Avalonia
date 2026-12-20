using System.Collections.Concurrent;

namespace OpenDevTools.Avalonia.Common;

/// <summary>
/// Provides lazily initialized, shared <see cref="Cursor"/> instances for standard cursor types.
/// Avalonia does not expose a static <c>Cursors</c> cache, so reusing instances avoids leaking native handles.
/// </summary>
internal static class DevCursors
{
    private static readonly ConcurrentDictionary<StandardCursorType, Cursor> Cache = new();

    public static Cursor Arrow => Get(StandardCursorType.Arrow);

    public static Cursor Cross => Get(StandardCursorType.Cross);

    public static Cursor Hand => Get(StandardCursorType.Hand);

    public static Cursor SizeWestEast => Get(StandardCursorType.SizeWestEast);

    public static Cursor SizeAll => Get(StandardCursorType.SizeAll);

    public static Cursor Get(StandardCursorType type)
    {
        return Cache.GetOrAdd(type, static t => new Cursor(t));
    }
}
