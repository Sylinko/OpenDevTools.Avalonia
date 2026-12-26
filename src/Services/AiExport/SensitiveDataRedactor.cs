using System.Reflection;
using System.Security;
using System.Text.RegularExpressions;
using Avalonia.Controls.Presenters;

namespace OpenDevTools.Avalonia.Services.AiExport;

/// <summary>
/// Five-layer, correlation-preserving secret and PII redactor for AI diagnostic exports.
/// </summary>
internal sealed class SensitiveDataRedactor
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(150);

    // Avalonia-specific keys that contain words like "Password", "Key", or "Token" without being secrets.
    private static readonly HashSet<string> SafeKeyAllowlist = new(StringComparer.OrdinalIgnoreCase)
    {
        "PasswordChar",
        "RevealPassword",
        "HasPassword",
        "IsPasswordVisible",
        "PasswordStrength",
        "TokenCount",
        "MaxTokens",
        "CancellationToken",
        "ResourceKey",
        "HotKey",
        "KeyGesture",
        "KeyModifiers",
        "PrimaryKey",
        "Key",
        "PhysicalKey",
        "KeySymbol",
        "SortKey",
        "RecycleKey",
        "DictionaryKey",
        "KeyTip",
        "AccessKey",
    };

    private static readonly HashSet<string> SensitiveKeyTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "password",
        "passwd",
        "pwd",
        "secret",
        "token",
        "apikey",
        "authorization",
        "cookie",
        "setcookie",
        "privatekey",
        "credential",
        "credentials",
        "connectionstring",
        "passphrase",
        "sessionid",
        "refreshtoken",
        "accesskey",
        "sharedaccesskey",
        "clientsecret",
        "bearer",
        "sas",
    };

    private static readonly Regex DataUriRegex = new(
        @"data:(?<mime>[a-zA-Z0-9.+/-]+);base64,[A-Za-z0-9+/=]{32,}",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        RegexTimeout);

    private static readonly Regex PemBlockRegex = new(
        @"-----BEGIN [A-Z0-9 ]*PRIVATE KEY-----[\s\S]*?-----END [A-Z0-9 ]*PRIVATE KEY-----",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        RegexTimeout);

    private static readonly Regex JwtRegex = new(
        @"\beyJ[A-Za-z0-9_-]{10,}\.eyJ[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{10,}\b",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        RegexTimeout);

    private static readonly Regex KnownKeyPrefixRegex = new(
        @"\b(?:sk-ant-[A-Za-z0-9_-]{16,}|sk-(?:proj-|live-|test-)?[A-Za-z0-9_-]{20,}|rk_live_[A-Za-z0-9_-]{16,}|AIza[0-9A-Za-z_-]{30,}|gh[pousr]_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{22,}|glpat-[A-Za-z0-9_-]{20,}|AKIA[0-9A-Z]{16}|xox[baprs]-[0-9A-Za-z-]{16,}|hf_[A-Za-z0-9]{20,})\b",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        RegexTimeout);

    private static readonly Regex AuthHeaderRegex = new(
        @"\b(Bearer|Basic)\s+([A-Za-z0-9._~+/=-]{12,})",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        RegexTimeout);

    private static readonly Regex UriUserInfoRegex = new(
        @"([a-zA-Z][a-zA-Z0-9+.-]*://[^:/\s@]+:)([^@\s/]+)(@)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        RegexTimeout);

    private static readonly Regex UriSensitiveQueryRegex = new(
        @"([?&](?:access_token|api_key|apikey|token|sig|secret|password|pwd|auth|key)=)([^&#\s]+)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        RegexTimeout);

    private static readonly Regex ConnectionStringSecretRegex = new(
        @"\b((?:Password|Pwd|AccountKey|SharedAccessKey|AccessKey|ClientSecret|Secret)\s*=\s*)([^;""'\r\n]+)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        RegexTimeout);

    private static readonly Regex AssignmentSecretRegex = new(
        @"(?:""([A-Za-z_][A-Za-z0-9_.-]*)""|\b([A-Za-z_][A-Za-z0-9_.-]*))\s*([=:])\s*[""']?([^\s""';,}\]]{4,})[""']?",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        RegexTimeout);

    private static readonly Regex StandaloneCandidateRegex = new(
        @"(?<![A-Za-z0-9+/=._:-])([A-Za-z0-9+/=_-]{32,})(?![A-Za-z0-9+/=._:-])",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        RegexTimeout);

    private static readonly Regex EmailRegex = new(
        @"\b[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}\b",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        RegexTimeout);

    private static readonly Regex PhoneRegex = new(
        @"(?<![\d-])(?:\+?\d{1,3}[\s-]?)?(?:\(?\d{3}\)?[\s-]?)\d{3,4}[\s-]?\d{4}(?![\d-])",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        RegexTimeout);

    private static readonly Regex CardCandidateRegex = new(
        @"(?<!\d)\d(?:[ -]?\d){12,18}(?!\d)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        RegexTimeout);

    private static readonly Regex HexColorRegex = new(
        @"^#[0-9A-Fa-f]{6}(?:[0-9A-Fa-f]{2})?$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        RegexTimeout);

    private static readonly Regex SvgPathRegex = new(
        @"^[MmZzLlHhVvCcSsQqTtAa0-9\s,.\-+eE]+$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        RegexTimeout);

    private static readonly Regex DottedTypeNameRegex = new(
        @"^[A-Za-z_][A-Za-z0-9_]*(?:\.[A-Za-z_][A-Za-z0-9_]*){2,}$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        RegexTimeout);

    private readonly HashSet<string> _extraSensitiveKeys;
    private readonly HashSet<string> _registeredPropertyNames = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _correlationMap = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _categoryCounters = new(StringComparer.Ordinal);

    public SensitiveDataRedactor(AiRedactionMode mode, IEnumerable<string>? extraSensitiveKeys = null)
    {
        Mode = mode;
        _extraSensitiveKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (extraSensitiveKeys is null)
        {
            return;
        }

        foreach (var key in extraSensitiveKeys)
        {
            if (!string.IsNullOrWhiteSpace(key))
            {
                _extraSensitiveKeys.Add(key.Trim());
            }
        }
    }

    public AiRedactionMode Mode { get; }

    public int RedactedCount { get; private set; }

    public static bool IsSensitiveControl(object? target)
    {
        if (target is TextBox { PasswordChar: not '\0' })
        {
            return true;
        }

        return target is Visual visual &&
               visual.GetSelfAndVisualAncestors().OfType<TextBox>().Any(static tb => tb.PasswordChar != '\0');
    }

    public static bool IsSensitiveControlTextProperty(object? target, AvaloniaProperty? property, string? propertyName = null)
    {
        if (!IsSensitiveControl(target))
        {
            return false;
        }

        if (property is not null &&
            (ReferenceEquals(property, TextBox.TextProperty) ||
             ReferenceEquals(property, TextPresenter.TextProperty) ||
             ReferenceEquals(property, TextPresenter.PreeditTextProperty)))
        {
            return true;
        }

        return string.Equals(propertyName, nameof(TextBox.Text), StringComparison.Ordinal) ||
               string.Equals(propertyName, nameof(TextBox.SelectedText), StringComparison.Ordinal) ||
               string.Equals(propertyName, nameof(TextPresenter.PreeditText), StringComparison.Ordinal);
    }

    public static bool IsSensitiveMember(MemberInfo? member, object? value)
    {
        if (value is SecureString)
        {
            return true;
        }

        if (member is null)
        {
            return false;
        }

        if (member.GetCustomAttribute<PasswordPropertyTextAttribute>()?.Password == true)
        {
            return true;
        }

        foreach (var attr in member.GetCustomAttributes(inherit: true))
        {
            var attrType = attr.GetType();
            if (!string.Equals(attrType.FullName, "System.ComponentModel.DataAnnotations.DataTypeAttribute", StringComparison.Ordinal))
            {
                continue;
            }

            var dataTypeValue = attrType.GetProperty("DataType")?.GetValue(attr);
            if (dataTypeValue is not null && string.Equals(dataTypeValue.ToString(), "Password", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    public void RegisterSensitivePropertyName(string? propertyName)
    {
        if (!string.IsNullOrWhiteSpace(propertyName))
        {
            _registeredPropertyNames.Add(propertyName.Trim());
        }
    }

    public bool IsSensitiveKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        var trimmed = key.Trim();
        if (SafeKeyAllowlist.Contains(trimmed))
        {
            return false;
        }

        if (_registeredPropertyNames.Contains(trimmed) || _extraSensitiveKeys.Contains(trimmed))
        {
            return true;
        }

        var tokens = SplitKeyTokens(trimmed);
        var merged = string.Concat(tokens);
        if (SensitiveKeyTokens.Contains(merged) || _extraSensitiveKeys.Contains(merged))
        {
            return true;
        }

        foreach (var token in tokens)
        {
            if (SensitiveKeyTokens.Contains(token) || _extraSensitiveKeys.Contains(token))
            {
                return true;
            }
        }

        // Handle compound camelCase keys like "loginPassword" or "apiKeyValue".
        for (var i = 0; i + 1 < tokens.Count; i++)
        {
            var pair = string.Concat(tokens[i], tokens[i + 1]);
            if (SensitiveKeyTokens.Contains(pair))
            {
                return true;
            }
        }

        return false;
    }

    public string RedactValue(string? key, string? value, bool isUserText = false)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value ?? string.Empty;
        }

        if (Mode == AiRedactionMode.Off)
        {
            return value;
        }

        if (IsSensitiveKey(key))
        {
            var category = key?.Contains("pass", StringComparison.OrdinalIgnoreCase) == true ? "password" : "secret";
            return RegisterPlaceholder(category, value);
        }

        if (Mode == AiRedactionMode.Strict && isUserText)
        {
            return $"<text len={value.Length.ToString(CultureInfo.InvariantCulture)}>";
        }

        return RedactFreeText(value);
    }

    public string RedactUserText(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        if (Mode == AiRedactionMode.Off)
        {
            return text;
        }

        return Mode == AiRedactionMode.Strict
            ? $"<text len={text.Length.ToString(CultureInfo.InvariantCulture)}>"
            : RedactFreeText(text);
    }

    public string RedactFreeText(string text)
    {
        if (string.IsNullOrEmpty(text) || Mode == AiRedactionMode.Off)
        {
            return text;
        }

        var result = text;

        // Layer 4a: DataURI binary folding (saves massive tokens and prevents entropy false positives).
        result = SafeReplace(DataUriRegex, result, match =>
        {
            var mime = match.Groups["mime"].Value;
            return RegisterBinaryPlaceholder(mime, match.Value);
        });

        // Layer 3: High-precision secret signatures.
        result = SafeReplace(PemBlockRegex, result, match => RegisterPlaceholder("private-key", match.Value));
        result = SafeReplace(JwtRegex, result, match => RegisterPlaceholder("jwt", match.Value));
        result = SafeReplace(KnownKeyPrefixRegex, result, match => RegisterPlaceholder("api-key", match.Value));
        result = SafeReplace(AuthHeaderRegex, result, match =>
            $"{match.Groups[1].Value} {RegisterPlaceholder("token", match.Groups[2].Value)}");

        // Layer 2: Selective URI userinfo/query and connection string scrubbing.
        result = SafeReplace(UriUserInfoRegex, result, match =>
            $"{match.Groups[1].Value}{RegisterPlaceholder("password", match.Groups[2].Value)}{match.Groups[3].Value}");
        result = SafeReplace(UriSensitiveQueryRegex, result, match =>
            $"{match.Groups[1].Value}{RegisterPlaceholder("secret", match.Groups[2].Value)}");
        result = SafeReplace(ConnectionStringSecretRegex, result, match =>
            $"{match.Groups[1].Value}{RegisterPlaceholder("secret", match.Groups[2].Value)}");

        // Layer 4b: Context-gated Shannon entropy for unknown keys/secrets and JSON/short sensitive assignments.
        result = SafeReplace(AssignmentSecretRegex, result, match =>
        {
            var key = match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value;
            var value = match.Groups[4].Value;
            if (IsPlaceholder(value) || IsSafeEntropyCandidate(value))
            {
                return match.Value;
            }

            if (IsSensitiveKey(key))
            {
                if (IsBooleanOrNullLiteral(value) || IsAuthSchemeKeyword(key, value))
                {
                    return match.Value;
                }

                var replaced = RegisterPlaceholder(
                    key.Contains("pass", StringComparison.OrdinalIgnoreCase) ? "password" : "secret",
                    value);
                return ReplaceGroupValue(match, 4, replaced);
            }

            if (value.Length >= 16 && CountCharClasses(value) >= 2 && CalculateShannonEntropy(value) >= 3.8 &&
                HasAssignmentSecretHint(key))
            {
                var replaced = RegisterPlaceholder("secret", value);
                return ReplaceGroupValue(match, 4, replaced);
            }

            return match.Value;
        });

        result = SafeReplace(StandaloneCandidateRegex, result, match =>
        {
            var value = match.Groups[1].Value;
            if (IsPlaceholder(value) || IsSafeEntropyCandidate(value))
            {
                return match.Value;
            }

            if (CountCharClasses(value) >= 3 && CalculateShannonEntropy(value) >= 4.8)
            {
                return RegisterPlaceholder("secret", value);
            }

            return match.Value;
        });

        if (Mode == AiRedactionMode.Strict)
        {
            result = SafeReplace(EmailRegex, result, match => RegisterPlaceholder("email", match.Value));
            result = SafeReplace(CardCandidateRegex, result, match =>
                PassesLuhnCheck(match.Value) ? RegisterPlaceholder("card", match.Value) : match.Value);
            result = SafeReplace(PhoneRegex, result, match => RegisterPlaceholder("phone", match.Value));
        }

        return result;
    }

    internal static double CalculateShannonEntropy(ReadOnlySpan<char> input)
    {
        if (input.IsEmpty)
        {
            return 0.0;
        }

        Span<int> asciiCounts = stackalloc int[128];
        Dictionary<char, int>? nonAsciiCounts = null;
        foreach (var ch in input)
        {
            if (ch < 128)
            {
                asciiCounts[ch]++;
            }
            else
            {
                nonAsciiCounts ??= new Dictionary<char, int>();
                nonAsciiCounts[ch] = nonAsciiCounts.TryGetValue(ch, out var existing) ? existing + 1 : 1;
            }
        }

        var len = (double)input.Length;
        var entropy = 0.0;
        foreach (var count in asciiCounts)
        {
            if (count <= 0)
            {
                continue;
            }

            var p = count / len;
            entropy -= p * Math.Log2(p);
        }

        if (nonAsciiCounts is not null)
        {
            foreach (var count in nonAsciiCounts.Values)
            {
                var p = count / len;
                entropy -= p * Math.Log2(p);
            }
        }

        return entropy;
    }

    private string RegisterPlaceholder(string category, string rawValue)
    {
        var mapKey = string.Concat(category, "\0", rawValue);
        if (_correlationMap.TryGetValue(mapKey, out var existing))
        {
            RedactedCount++;
            return existing;
        }

        var nextId = _categoryCounters.TryGetValue(category, out var count) ? count + 1 : 1;
        _categoryCounters[category] = nextId;
        var placeholder = $"<redacted:{category}#{nextId.ToString(CultureInfo.InvariantCulture)} len={rawValue.Length.ToString(CultureInfo.InvariantCulture)}>";
        _correlationMap[mapKey] = placeholder;
        RedactedCount++;
        return placeholder;
    }

    private string RegisterBinaryPlaceholder(string mime, string rawValue)
    {
        var mapKey = string.Concat("binary\0", rawValue);
        if (_correlationMap.TryGetValue(mapKey, out var existing))
        {
            RedactedCount++;
            return existing;
        }

        var nextId = _categoryCounters.TryGetValue("binary", out var count) ? count + 1 : 1;
        _categoryCounters["binary"] = nextId;
        var placeholder = $"<binary:data-uri#{nextId.ToString(CultureInfo.InvariantCulture)} {mime} len={Humanizer.HumanizeNumber(rawValue.Length)}>";
        _correlationMap[mapKey] = placeholder;
        RedactedCount++;
        return placeholder;
    }

    private static bool IsBooleanOrNullLiteral(string value)
    {
        return string.Equals(value, "null", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(value, "true", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(value, "false", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsAuthSchemeKeyword(string key, string value)
    {
        if (!key.Contains("authorization", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return string.Equals(value, "Bearer", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(value, "Basic", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(value, "Digest", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(value, "Negotiate", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(value, "NTLM", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(value, "OAuth", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsPlaceholder(string value)
    {
        return value.StartsWith("<redacted:", StringComparison.Ordinal) ||
               value.StartsWith("<binary:", StringComparison.Ordinal) ||
               value.StartsWith("<text ", StringComparison.Ordinal);
    }

    private static bool IsSafeEntropyCandidate(string value)
    {
        if (Guid.TryParse(value, out _))
        {
            return true;
        }

        if (value.StartsWith("avares://", StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (SafeIsMatch(HexColorRegex, value) || SafeIsMatch(DottedTypeNameRegex, value))
        {
            return true;
        }

        return value.Length >= 8 &&
               value[0] is 'M' or 'm' &&
               SafeIsMatch(SvgPathRegex, value);
    }

    private static bool HasAssignmentSecretHint(string key)
    {
        return key.Contains("key", StringComparison.OrdinalIgnoreCase) ||
               key.Contains("auth", StringComparison.OrdinalIgnoreCase) ||
               key.Contains("cred", StringComparison.OrdinalIgnoreCase) ||
               key.Contains("sign", StringComparison.OrdinalIgnoreCase) ||
               key.Contains("salt", StringComparison.OrdinalIgnoreCase);
    }

    private static int CountCharClasses(ReadOnlySpan<char> value)
    {
        var hasLower = false;
        var hasUpper = false;
        var hasDigit = false;
        var hasSymbol = false;

        foreach (var ch in value)
        {
            if (char.IsLower(ch))
            {
                hasLower = true;
            }
            else if (char.IsUpper(ch))
            {
                hasUpper = true;
            }
            else if (char.IsDigit(ch))
            {
                hasDigit = true;
            }
            else if (!char.IsWhiteSpace(ch))
            {
                hasSymbol = true;
            }
        }

        return (hasLower ? 1 : 0) + (hasUpper ? 1 : 0) + (hasDigit ? 1 : 0) + (hasSymbol ? 1 : 0);
    }

    private static bool PassesLuhnCheck(string candidate)
    {
        var sum = 0;
        var digits = 0;
        var doubleDigit = false;

        for (var i = candidate.Length - 1; i >= 0; i--)
        {
            var ch = candidate[i];
            if (!char.IsAsciiDigit(ch))
            {
                continue;
            }

            var d = ch - '0';
            if (doubleDigit)
            {
                d *= 2;
                if (d > 9)
                {
                    d -= 9;
                }
            }

            sum += d;
            digits++;
            doubleDigit = !doubleDigit;
        }

        return digits is >= 13 and <= 19 && sum % 10 == 0;
    }

    private static List<string> SplitKeyTokens(string key)
    {
        var tokens = new List<string>(4);
        var start = 0;

        for (var i = 0; i < key.Length; i++)
        {
            var ch = key[i];
            if (ch is '_' or '-' or '.' or '/' or ':' or ' ')
            {
                if (i > start)
                {
                    tokens.Add(key[start..i]);
                }

                start = i + 1;
                continue;
            }

            if (i > start &&
                char.IsUpper(ch) &&
                (char.IsLower(key[i - 1]) || (i + 1 < key.Length && char.IsLower(key[i + 1]))))
            {
                tokens.Add(key[start..i]);
                start = i;
            }
        }

        if (start < key.Length)
        {
            tokens.Add(key[start..]);
        }

        return tokens;
    }

    private static string ReplaceGroupValue(Match match, int groupIndex, string replacement)
    {
        var group = match.Groups[groupIndex];
        var localStart = group.Index - match.Index;
        return string.Concat(
            match.Value.AsSpan(0, localStart),
            replacement,
            match.Value.AsSpan(localStart + group.Length));
    }

    private static string SafeReplace(Regex regex, string input, MatchEvaluator evaluator)
    {
        try
        {
            return regex.Replace(input, evaluator);
        }
        catch (RegexMatchTimeoutException)
        {
            return input;
        }
    }

    private static bool SafeIsMatch(Regex regex, string input)
    {
        try
        {
            return regex.IsMatch(input);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }
}
