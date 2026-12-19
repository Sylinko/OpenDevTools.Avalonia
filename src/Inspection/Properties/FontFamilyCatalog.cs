using System.Globalization;
using System.Text;
using Avalonia.Media;

namespace ClassicDiagnostics.Avalonia.Inspection.Properties;

/// <summary>
/// Provides a lazy, process-lifetime snapshot of system font families with on-demand
/// glyph typeface metadata lookup for safe previews and alias-aware searching.
/// </summary>
internal sealed class FontFamilyCatalog
{
    public static FontFamilyCatalog Shared { get; } = new();

    public IReadOnlyList<Item> Items => _snapshot.Value.Items;

    private readonly Lazy<Snapshot> _snapshot;

    public FontFamilyCatalog()
    {
        _snapshot = new Lazy<Snapshot>(CreateSnapshot, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    public Item? Find(string? fontFamilyName)
    {
        return string.IsNullOrWhiteSpace(fontFamilyName)
            ? null
            : _snapshot.Value.ByName.GetValueOrDefault(fontFamilyName.Trim());
    }

    public static Item CreateCustomItem(FontFamily fontFamily)
    {
        var isEmbedded = IsEmbeddedFontFamily(fontFamily);
        var displayName = isEmbedded
            ? $"{fontFamily.Name} (Embedded)"
            : fontFamily.Name;
        var canPreview = CanResolveTypeface(fontFamily);
        return new CatalogItem(
            null,
            fontFamily.Name,
            fontFamily,
            displayName,
            isMissing: false,
            isCustom: true,
            canPreview: canPreview);
    }

    internal static bool IsEmbeddedFontFamily(FontFamily fontFamily)
    {
        return fontFamily.Key is { Source.IsAbsoluteUri: true } key &&
            !string.Equals(key.Source.Scheme, FontManager.CompositeFontScheme, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(key.Source.Scheme, FontManager.SystemFontScheme, StringComparison.OrdinalIgnoreCase);
    }

    public static Item CreateMissingItem(string fontFamilyName)
    {
        var trimmed = fontFamilyName.Trim();
        return new CatalogItem(null, trimmed, FontFamily.Default, $"{trimmed} (Not Installed)", isMissing: true, isCustom: false, canPreview: false);
    }

    private static bool CanResolveTypeface(FontFamily fontFamily)
    {
        try
        {
            return FontManager.Current.TryGetGlyphTypeface(new Typeface(fontFamily), out _);
        }
        catch
        {
            return false;
        }
    }

    public void EnsureMetadata(Item item)
    {
        if (item is not CatalogItem catalogItem)
        {
            throw new ArgumentException("The item does not belong to this catalog.", nameof(item));
        }

        if (!catalogItem.BeginMetadataLoad())
        {
            return;
        }

        try
        {
            var metadata = ReadMetadata(item.FontFamily);
            if (metadata.IsAvailable)
            {
                catalogItem.PublishMetadata(metadata);
                return;
            }

            catalogItem.PublishMetadataFailure();
        }
        catch
        {
            catalogItem.PublishMetadataFailure();
        }
    }

    public static string NormalizeSearchText(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var decomposed = value.Trim().Normalize(NormalizationForm.FormD);
        var result = new StringBuilder(decomposed.Length);
        var previousWasWhitespace = false;

        foreach (var character in decomposed)
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(character);
            if (category is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark)
            {
                continue;
            }

            if (char.IsWhiteSpace(character))
            {
                if (!previousWasWhitespace)
                {
                    result.Append(' ');
                }

                previousWasWhitespace = true;
                continue;
            }

            result.Append(char.ToUpperInvariant(character));
            previousWasWhitespace = false;
        }

        return result.ToString().Normalize(NormalizationForm.FormC);
    }

    private static Metadata ReadMetadata(FontFamily fontFamily)
    {
        if (!FontManager.Current.SystemFonts.TryGetGlyphTypeface(
                fontFamily.Name,
                FontStyle.Normal,
                FontWeight.Normal,
                FontStretch.Normal,
                out var glyphTypeface))
        {
            return Metadata.Unavailable;
        }

        var familyNames = new List<string>
        {
            fontFamily.Name,
            glyphTypeface.FamilyName,
            glyphTypeface.TypographicFamilyName,
        };
        familyNames.AddRange(glyphTypeface.FamilyNames.Values);

        var distinctFamilyNames = familyNames
            .Where(static name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var searchNames = new List<string>(distinctFamilyNames);
        foreach (var faceName in glyphTypeface.FaceNames.Values.Where(static name => !string.IsNullOrWhiteSpace(name)))
        {
            searchNames.AddRange(distinctFamilyNames.Select(familyName => $"{familyName} {faceName}"));
        }

        return new Metadata(true, glyphTypeface.TypographicFamilyName, searchNames);
    }

    private Snapshot CreateSnapshot()
    {
        try
        {
            var items = FontManager.Current.SystemFonts
                .Where(static family => !string.IsNullOrWhiteSpace(family.Name))
                .GroupBy(static family => family.Name, StringComparer.OrdinalIgnoreCase)
                .Select(static group => group.First())
                .Select(family => new CatalogItem(this, family.Name, family, family.Name))
                .OrderBy(static item => item.DisplayName, StringComparer.CurrentCultureIgnoreCase)
                .ToArray();

            return new Snapshot(
                items,
                items.ToDictionary<CatalogItem, string, Item>(
                    static item => item.FontFamilyName,
                    static item => item,
                    StringComparer.OrdinalIgnoreCase));
        }
        catch
        {
            return new Snapshot([], new Dictionary<string, Item>(StringComparer.OrdinalIgnoreCase));
        }
    }

    private static string[] NormalizeNames(IEnumerable<string> names)
    {
        return names
            .Select(NormalizeSearchText)
            .Where(static name => name.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    private enum MetadataState
    {
        NotLoaded,
        Loading,
        Loaded,
        Failed,
    }

    internal sealed record Metadata(
        bool IsAvailable,
        string? TypographicFamilyName,
        IReadOnlyList<string> SearchNames)
    {
        public static Metadata Unavailable { get; } = new(false, null, []);
    }

    internal abstract class Item
    {
        public string FontFamilyName { get; }

        public FontFamily FontFamily { get; }

        public string DisplayName { get; }

        public bool IsMissing { get; }

        public bool IsCustom { get; }

        public FontFamily PreviewFontFamily
        {
            get
            {
                if (IsCustom || IsMissing)
                {
                    return _previewFontFamily;
                }

                EnsureMetadata();
                return _previewFontFamily;
            }
        }

        public bool HasWarning => IsMissing || _metadataState == MetadataState.Failed;

        public string? ToolTip
        {
            get
            {
                if (IsMissing)
                {
                    return "Font is not installed on this system.";
                }

                if (IsCustom)
                {
                    return _metadataState == MetadataState.Failed
                        ? $"{FontFamilyName} (preview unavailable)"
                        : FontFamilyName;
                }

                EnsureMetadata();
                return _metadataState switch
                {
                    MetadataState.Failed => "Font preview unavailable.",
                    MetadataState.Loaded when !string.Equals(
                        _typographicFamilyName,
                        DisplayName,
                        StringComparison.OrdinalIgnoreCase) => _typographicFamilyName,
                    _ => null,
                };
            }
        }

        private readonly FontFamilyCatalog? _catalog;
        private string[] _normalizedSearchNames;
        private FontFamily _previewFontFamily;
        private string? _typographicFamilyName;
        private MetadataState _metadataState;

        protected Item(
            FontFamilyCatalog? catalog,
            string fontFamilyName,
            FontFamily fontFamily,
            string displayName,
            bool isMissing = false,
            bool isCustom = false,
            bool canPreview = true)
        {
            _catalog = catalog;
            FontFamilyName = fontFamilyName.Trim();
            FontFamily = fontFamily;
            DisplayName = displayName.Trim();
            IsMissing = isMissing;
            IsCustom = isCustom;
            _previewFontFamily = isMissing || (isCustom && !canPreview) ? FontFamily.Default : fontFamily;

            _normalizedSearchNames = NormalizeNames([fontFamilyName, displayName]);
            _metadataState = isMissing || (isCustom && !canPreview)
                ? MetadataState.Failed
                : isCustom
                    ? MetadataState.Loaded
                    : MetadataState.NotLoaded;
        }

        public bool Matches(string normalizedQuery)
        {
            return normalizedQuery.Length == 0 ||
                _normalizedSearchNames.Any(name => name.Contains(normalizedQuery, StringComparison.Ordinal));
        }

        protected bool TryBeginMetadataLoad()
        {
            if (_metadataState != MetadataState.NotLoaded)
            {
                return false;
            }

            _metadataState = MetadataState.Loading;
            return true;
        }

        protected void CompleteMetadata(Metadata metadata)
        {
            var seen = new HashSet<string>(_normalizedSearchNames, StringComparer.Ordinal);
            var normalizedSearchNames = new List<string>(_normalizedSearchNames);

            foreach (var value in metadata.SearchNames)
            {
                var normalizedName = NormalizeSearchText(value);
                if (normalizedName.Length == 0 || !seen.Add(normalizedName))
                {
                    continue;
                }

                normalizedSearchNames.Add(normalizedName);
            }

            _typographicFamilyName = string.IsNullOrWhiteSpace(metadata.TypographicFamilyName)
                ? null
                : metadata.TypographicFamilyName.Trim();
            _normalizedSearchNames = normalizedSearchNames.ToArray();
            _metadataState = MetadataState.Loaded;
        }

        protected void FailMetadataLoad()
        {
            _previewFontFamily = FontFamily.Default;
            _metadataState = MetadataState.Failed;
        }

        private void EnsureMetadata() => _catalog?.EnsureMetadata(this);
    }

    private sealed class CatalogItem(
        FontFamilyCatalog? catalog,
        string fontFamilyName,
        FontFamily fontFamily,
        string displayName,
        bool isMissing = false,
        bool isCustom = false,
        bool canPreview = true)
        : Item(catalog, fontFamilyName, fontFamily, displayName, isMissing, isCustom, canPreview)
    {
        public bool BeginMetadataLoad() => TryBeginMetadataLoad();

        public void PublishMetadata(Metadata metadata) => CompleteMetadata(metadata);

        public void PublishMetadataFailure() => FailMetadataLoad();
    }

    private sealed record Snapshot(IReadOnlyList<Item> Items, IReadOnlyDictionary<string, Item> ByName);
}
