namespace OpenDevTools.Avalonia;

/// <summary>
/// Selects the token and item budget preset used by AI-oriented Markdown exports.
/// </summary>
public enum AiExportPreset
{
    /// <summary>Compact context (~1.5K tokens) for quick questions and follow-up turns.</summary>
    Compact,

    /// <summary>Balanced default context (~4K tokens) for typical bug diagnosis.</summary>
    Standard,

    /// <summary>Expanded context (~12K tokens) for complex root-cause investigations.</summary>
    Deep,

    /// <summary>Large capped context (~30K tokens) preserving most available detail.</summary>
    Full,
}

/// <summary>
/// Controls how sensitive values are scrubbed during AI-oriented exports.
/// </summary>
public enum AiRedactionMode
{
    /// <summary>Redacts password inputs, sensitive keys, known secret formats, and gated high-entropy tokens.</summary>
    Secrets,

    /// <summary>Applies Secrets redaction plus PII scrubbing and summarizes arbitrary user text content.</summary>
    Strict,

    /// <summary>Disables automatic export redaction (use only with trusted local models).</summary>
    Off,
}

/// <summary>
/// Configures defaults for OpenDevTools AI-oriented diagnostic exports.
/// </summary>
public sealed class AiExportOptions
{
    /// <summary>
    /// Gets or sets the default budget preset used by Copy for AI actions.
    /// </summary>
    public AiExportPreset DefaultPreset { get; set; } = AiExportPreset.Standard;

    /// <summary>
    /// Gets or sets the default redaction profile applied to exported context.
    /// </summary>
    public AiRedactionMode RedactionMode { get; set; } = AiRedactionMode.Secrets;

    /// <summary>
    /// Gets or sets an optional maximum character budget override (clamped to 1,000–200,000).
    /// </summary>
    public int? CustomMaxCharacters { get; set; }

    /// <summary>
    /// Gets or sets whether XAML source snippets are included in element and issue-bundle exports by default.
    /// Defaults to <see langword="false"/> so exports stay compact with <c>file:line</c> pointers.
    /// </summary>
    public bool IncludeSourceContext { get; set; }

    /// <summary>
    /// Gets the collection of extra key/property name tokens that should always be treated as sensitive during redaction.
    /// </summary>
    public IList<string> ExtraSensitiveKeys { get; } = new List<string>();
}
