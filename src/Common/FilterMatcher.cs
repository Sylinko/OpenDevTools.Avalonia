using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

namespace OpenDevTools.Avalonia.Common;

internal sealed record FilterMatcherState(
    string FilterText,
    bool UseCaseSensitive,
    bool UseWholeWord,
    bool UseRegex)
{
    public static FilterMatcherState Default { get; } = new(string.Empty, false, false, false);

    public FilterMatcherState WithoutText() => this with { FilterText = string.Empty };
}

internal sealed class FilterMatcher : ObservableObject
{
    private static readonly TimeSpan RegexMatchTimeout = TimeSpan.FromMilliseconds(25);

    private string _filterText = string.Empty;
    private bool _useCaseSensitive;
    private bool _useWholeWord;
    private bool _useRegex;
    private Regex? _compiledRegex;
    private bool _hasRegexError;
    private bool _hasRegexTimedOut;

    [AllowNull]
    public string FilterText
    {
        get => _filterText;
        set
        {
            var normalized = value ?? string.Empty;
            if (string.Equals(_filterText, normalized, StringComparison.Ordinal))
            {
                return;
            }

            _filterText = normalized;
            InvalidateRegex();
            RaisePropertyChanged();
            RaisePropertyChanged(nameof(HasActiveFilter));
            FilterChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public bool UseCaseSensitive
    {
        get => _useCaseSensitive;
        set
        {
            if (_useCaseSensitive == value)
            {
                return;
            }

            _useCaseSensitive = value;
            InvalidateRegex();
            RaisePropertyChanged();
            FilterChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public bool UseWholeWord
    {
        get => _useWholeWord;
        set
        {
            if (_useWholeWord == value)
            {
                return;
            }

            _useWholeWord = value;
            InvalidateRegex();
            RaisePropertyChanged();
            FilterChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public bool UseRegex
    {
        get => _useRegex;
        set
        {
            if (_useRegex == value)
            {
                return;
            }

            _useRegex = value;
            InvalidateRegex();
            RaisePropertyChanged();
            FilterChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public bool HasActiveFilter => !string.IsNullOrEmpty(_filterText);

    public bool HasRegexError
    {
        get => _hasRegexError;
        private set => SetProperty(ref _hasRegexError, value);
    }

    public event EventHandler? FilterChanged;

    public FilterMatcherState CaptureState()
    {
        return new FilterMatcherState(_filterText, _useCaseSensitive, _useWholeWord, _useRegex);
    }

    public void ApplyState(FilterMatcherState state, bool notify = true)
    {
        var normalizedText = state.FilterText;
        var textChanged = !string.Equals(_filterText, normalizedText, StringComparison.Ordinal);
        var caseChanged = _useCaseSensitive != state.UseCaseSensitive;
        var wholeWordChanged = _useWholeWord != state.UseWholeWord;
        var regexChanged = _useRegex != state.UseRegex;
        var changed = textChanged || caseChanged || wholeWordChanged || regexChanged;

        if (!changed)
        {
            return;
        }

        _filterText = normalizedText;
        _useCaseSensitive = state.UseCaseSensitive;
        _useWholeWord = state.UseWholeWord;
        _useRegex = state.UseRegex;
        InvalidateRegex();

        if (textChanged)
        {
            RaisePropertyChanged(nameof(FilterText));
            RaisePropertyChanged(nameof(HasActiveFilter));
        }

        if (caseChanged)
        {
            RaisePropertyChanged(nameof(UseCaseSensitive));
        }

        if (wholeWordChanged)
        {
            RaisePropertyChanged(nameof(UseWholeWord));
        }

        if (regexChanged)
        {
            RaisePropertyChanged(nameof(UseRegex));
        }

        if (notify)
        {
            FilterChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public bool Matches(string? input)
    {
        if (string.IsNullOrEmpty(_filterText))
        {
            return true;
        }

        if (string.IsNullOrEmpty(input) || _hasRegexTimedOut)
        {
            return false;
        }

        var regex = EnsureRegex();
        if (regex is null)
        {
            return false;
        }

        try
        {
            return regex.IsMatch(input);
        }
        catch (RegexMatchTimeoutException)
        {
            _hasRegexTimedOut = true;
            HasRegexError = true;
            return false;
        }
    }

    private Regex? EnsureRegex()
    {
        if (_compiledRegex is not null || _hasRegexError || string.IsNullOrEmpty(_filterText))
        {
            return _compiledRegex;
        }

        try
        {
            var pattern = _useRegex ? _filterText : Regex.Escape(_filterText);
            if (_useWholeWord)
            {
                pattern = $@"\b(?:{pattern})\b";
            }

            var options = _useCaseSensitive
                ? RegexOptions.CultureInvariant
                : RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

            _compiledRegex = new Regex(pattern, options, RegexMatchTimeout);
            HasRegexError = false;
        }
        catch (ArgumentException)
        {
            _compiledRegex = null;
            HasRegexError = true;
        }

        return _compiledRegex;
    }

    private void InvalidateRegex()
    {
        _compiledRegex = null;
        _hasRegexTimedOut = false;
        HasRegexError = false;
    }
}