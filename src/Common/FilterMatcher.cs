using System.Text.RegularExpressions;

namespace ClassicDiagnostics.Avalonia.Common;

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
    private string _filterText = string.Empty;
    private bool _useCaseSensitive;
    private bool _useWholeWord;
    private bool _useRegex;
    private Regex? _compiledRegex;
    private bool _hasRegexError;

    public string FilterText
    {
        get => _filterText;
        set
        {
            if (SetProperty(ref _filterText, value))
            {
                InvalidateRegex();
                FilterChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public bool UseCaseSensitive
    {
        get => _useCaseSensitive;
        set
        {
            if (SetProperty(ref _useCaseSensitive, value))
            {
                InvalidateRegex();
                FilterChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public bool UseWholeWord
    {
        get => _useWholeWord;
        set
        {
            if (SetProperty(ref _useWholeWord, value))
            {
                InvalidateRegex();
                FilterChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public bool UseRegex
    {
        get => _useRegex;
        set
        {
            if (SetProperty(ref _useRegex, value))
            {
                InvalidateRegex();
                FilterChanged?.Invoke(this, EventArgs.Empty);
            }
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
        var changed = false;
        if (!string.Equals(_filterText, state.FilterText, StringComparison.Ordinal))
        {
            _filterText = state.FilterText;
            RaisePropertyChanged(nameof(FilterText));
            RaisePropertyChanged(nameof(HasActiveFilter));
            changed = true;
        }

        if (_useCaseSensitive != state.UseCaseSensitive)
        {
            _useCaseSensitive = state.UseCaseSensitive;
            RaisePropertyChanged(nameof(UseCaseSensitive));
            changed = true;
        }

        if (_useWholeWord != state.UseWholeWord)
        {
            _useWholeWord = state.UseWholeWord;
            RaisePropertyChanged(nameof(UseWholeWord));
            changed = true;
        }

        if (_useRegex != state.UseRegex)
        {
            _useRegex = state.UseRegex;
            RaisePropertyChanged(nameof(UseRegex));
            changed = true;
        }

        if (changed)
        {
            InvalidateRegex();
            if (notify)
            {
                FilterChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public bool Matches(string? input)
    {
        if (string.IsNullOrEmpty(_filterText))
        {
            return true;
        }

        if (string.IsNullOrEmpty(input))
        {
            return false;
        }

        var regex = EnsureRegex();
        return regex is not null && regex.IsMatch(input);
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

            _compiledRegex = new Regex(pattern, options);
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
        HasRegexError = false;
    }
}