namespace ClassicDiagnostics.Avalonia.Internals;

/// <summary>
/// Marker interface implemented by DevTools top-level windows so host inspection and freeze services
/// can reliably exclude DevTools UI from host operations.
/// </summary>
internal interface IDevToolsRoot;