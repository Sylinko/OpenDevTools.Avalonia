#if !NET9_0_OR_GREATER
namespace OpenDevTools.Avalonia.Common;

/// <summary>
/// Dedicated lock object type on pre-.NET 9 targets so <c>Lock</c> never aliases <see cref="object"/>.
/// </summary>
internal sealed class Lock;
#endif
