using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using OpenDevTools.Avalonia.Services.Console;
using OpenDevTools.Avalonia.Services.SourceMapping;

namespace OpenDevTools.Avalonia.Views.Console;

internal enum ConsolePropertyValueKind
{
    String,
    Number,
    Boolean,
    Null,
    Object,
}

internal sealed class ConsolePropertyItemViewModel
{
    public ConsolePropertyItemViewModel(
        string key,
        string valueDisplay,
        ConsolePropertyValueKind valueKind,
        Action<ConsolePropertyItemViewModel> filterAction,
        Action<ConsolePropertyItemViewModel> excludeAction,
        Action<string> copyValueAction)
    {
        Key = key;
        ValueDisplay = valueDisplay;
        ValueKind = valueKind;

        FilterCommand = new RelayCommand(() => filterAction(this));
        ExcludeCommand = new RelayCommand(() => excludeAction(this));
        CopyValueCommand = new RelayCommand(() => copyValueAction(ValueDisplay));
    }

    public string Key { get; }

    public string ValueDisplay { get; }

    public ConsolePropertyValueKind ValueKind { get; }

    public bool IsString => ValueKind == ConsolePropertyValueKind.String;

    public bool IsNumber => ValueKind == ConsolePropertyValueKind.Number;

    public bool IsBoolean => ValueKind == ConsolePropertyValueKind.Boolean;

    public bool IsNull => ValueKind == ConsolePropertyValueKind.Null;

    public bool IsObject => ValueKind == ConsolePropertyValueKind.Object;

    public string FormattedValueText => IsString ? $"\"{ValueDisplay}\"" : ValueDisplay;

    public ICommand FilterCommand { get; }

    public ICommand ExcludeCommand { get; }

    public ICommand CopyValueCommand { get; }
}

internal sealed class ConsoleStackTraceLine
{
    public ConsoleStackTraceLine(
        string prefixText,
        string? sourceDisplayText = null,
        string? sourceToolTip = null,
        string? suffixText = null,
        RelayCommand? openSourceCommand = null)
    {
        PrefixText = prefixText;
        SourceDisplayText = sourceDisplayText;
        SourceToolTip = sourceToolTip;
        SuffixText = suffixText;
        OpenSourceCommand = openSourceCommand;
    }

    public string PrefixText { get; }

    public string? SourceDisplayText { get; }

    public string? SourceToolTip { get; }

    public string? SuffixText { get; }

    public bool HasSourceLink => OpenSourceCommand is not null && !string.IsNullOrEmpty(SourceDisplayText);

    public bool HasSuffix => !string.IsNullOrEmpty(SuffixText);

    public RelayCommand? OpenSourceCommand { get; }
}

internal sealed class ConsoleLogDetailViewModel : ObservableObject, IDisposable
{
    private static readonly Regex StackTraceFileRegex = new(
        @"^(?<prefix>.*?\s+(?:in|位置)\s+)(?<path>(?:[A-Za-z]:[\\/]|/)[^\r\n:]+?):(?:line|行号)\s+(?<line>\d+)(?<suffix>.*)$",
        RegexOptions.Compiled,
        TimeSpan.FromMilliseconds(200));

    private readonly List<ConsolePropertyItemViewModel> _allProperties;
    private string _propertySearchText = string.Empty;
    private bool _isDisposed;

    public ConsoleLogDetailViewModel(
        DevToolsLogRecord record,
        Action<string, string, bool> filterPropertyAction,
        Action<string, CopyFeedbackState?> copyTextAction,
        Action<object>? locateElementAction,
        ISourceNavigationService? sourceNavigation = null)
    {
        Record = record;
        FullMessage = record.Message;
        MetadataText = FormatMetadata(record);
        HasException = record.Exception is not null;
        ExceptionHeader = record.Exception is { } ex ? $"{ex.GetType().FullName ?? ex.GetType().Name}: {ex.Message}" : string.Empty;
        ExceptionDetails = record.Exception?.ToString() ?? string.Empty;
        ExceptionLines = ParseExceptionLines(ExceptionDetails, sourceNavigation, ExceptionHeader);
        HasVisualSource = record.VisualSource is { } wr && wr.TryGetTarget(out _);

        _allProperties = BuildPropertyItems(record.Properties, filterPropertyAction, copyTextAction);
        FilteredProperties = new ObservableCollection<ConsolePropertyItemViewModel>(_allProperties);

        CopyTextFeedback = new CopyFeedbackState("Copy");
        CopyJsonFeedback = new CopyFeedbackState("JSON");

        CopyTextCommand = new RelayCommand(() => copyTextAction(ConsoleLogExporter.ExportSingleAsText(Record), CopyTextFeedback));
        CopyJsonCommand = new RelayCommand(() => copyTextAction(ConsoleLogExporter.ExportSingleAsJson(Record), CopyJsonFeedback));
        LocateElementCommand = new RelayCommand(
            () =>
            {
                if (Record.VisualSource is { } targetRef && targetRef.TryGetTarget(out var target))
                {
                    locateElementAction?.Invoke(target);
                }
            },
            () => Record.VisualSource is { } targetRef && targetRef.TryGetTarget(out _));
    }

    public DevToolsLogRecord Record { get; private set; }

    public string FullMessage { get; }

    public string MetadataText
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public void UpdateCoalescedMetadata(DevToolsLogRecord updated)
    {
        Record = updated;
        MetadataText = FormatMetadata(updated);
    }

    private static string FormatMetadata(DevToolsLogRecord record)
    {
        var baseText =
            $"Thread #{record.ThreadId.ToString(CultureInfo.InvariantCulture)} · Seq #{record.SequenceId.ToString(CultureInfo.InvariantCulture)}";
        return record.RepeatCount > 1 ? $"{baseText} · ×{record.RepeatCount.ToString(CultureInfo.InvariantCulture)}" : baseText;
    }

    public bool HasProperties => _allProperties.Count > 0;

    public bool HasFilteredProperties => FilteredProperties.Count > 0;

    public bool ShowNoMatchingProperties => HasProperties && FilteredProperties.Count == 0;

    public bool HasException { get; }

    public string ExceptionHeader { get; }

    public string ExceptionDetails { get; }

    public IReadOnlyList<ConsoleStackTraceLine> ExceptionLines { get; }

    public bool HasVisualSource { get; }

    internal static IReadOnlyList<ConsoleStackTraceLine> ParseExceptionLines(
        string details,
        ISourceNavigationService? sourceNavigation,
        string? headerToSkip = null)
    {
        if (string.IsNullOrEmpty(details))
        {
            return [];
        }

        var rawLines = details.ReplaceLineEndings("\n").Split('\n');
        var startIndex = !string.IsNullOrEmpty(headerToSkip) && rawLines.Length > 0 &&
            string.Equals(rawLines[0].Trim(), headerToSkip.Trim(), StringComparison.Ordinal)
                ? 1
                : 0;
        var result = new List<ConsoleStackTraceLine>(rawLines.Length - startIndex);
        for (var i = startIndex; i < rawLines.Length; i++)
        {
            var rawLine = rawLines[i];
            Match match;
            try
            {
                match = StackTraceFileRegex.Match(rawLine);
            }
            catch (RegexMatchTimeoutException)
            {
                result.Add(new ConsoleStackTraceLine(rawLine));
                continue;
            }

            if (!match.Success ||
                !int.TryParse(match.Groups["line"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var lineNumber) ||
                lineNumber <= 0)
            {
                result.Add(new ConsoleStackTraceLine(rawLine));
                continue;
            }

            var path = match.Groups["path"].Value.Trim();
            var prefix = match.Groups["prefix"].Value;
            var suffix = match.Groups["suffix"].Value;
            var display = $"{Path.GetFileName(path)}:{lineNumber.ToString(CultureInfo.InvariantCulture)}";
            var toolTip = $"{path}:{lineNumber.ToString(CultureInfo.InvariantCulture)}";

            RelayCommand? openCommand = null;
            if (sourceNavigation is not null &&
                Uri.TryCreate(path, UriKind.Absolute, out var uri))
            {
                var location = new SourceLocation(path, uri, lineNumber, 1, SourceOriginKind.CSharp);
                openCommand = new RelayCommand(
                    () => sourceNavigation.Open(location),
                    () => sourceNavigation.CanOpen(location));
            }

            result.Add(new ConsoleStackTraceLine(prefix, display, toolTip, suffix, openCommand));
        }

        return result;
    }

    public ObservableCollection<ConsolePropertyItemViewModel> FilteredProperties { get; }

    public string PropertySearchText
    {
        get => _propertySearchText;
        set
        {
            if (SetProperty(ref _propertySearchText, value))
            {
                ApplyPropertyFilter();
            }
        }
    }

    public CopyFeedbackState CopyTextFeedback { get; }

    public CopyFeedbackState CopyJsonFeedback { get; }

    public ICommand CopyTextCommand { get; }

    public ICommand CopyJsonCommand { get; }

    public ICommand LocateElementCommand { get; }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        CopyTextFeedback.Dispose();
        CopyJsonFeedback.Dispose();
    }

    private void ApplyPropertyFilter()
    {
        FilteredProperties.Clear();
        if (string.IsNullOrWhiteSpace(_propertySearchText))
        {
            foreach (var item in _allProperties)
            {
                FilteredProperties.Add(item);
            }
        }
        else
        {
            var term = _propertySearchText.Trim();
            foreach (var item in _allProperties)
            {
                if (item.Key.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    item.ValueDisplay.Contains(term, StringComparison.OrdinalIgnoreCase))
                {
                    FilteredProperties.Add(item);
                }
            }
        }

        RaisePropertyChanged(nameof(HasFilteredProperties));
        RaisePropertyChanged(nameof(ShowNoMatchingProperties));
    }

    private static List<ConsolePropertyItemViewModel> BuildPropertyItems(
        IReadOnlyList<KeyValuePair<string, object?>>? properties,
        Action<string, string, bool> filterPropertyAction,
        Action<string, CopyFeedbackState?> copyTextAction)
    {
        if (properties is null || properties.Count == 0)
        {
            return [];
        }

        var items = new List<ConsolePropertyItemViewModel>(properties.Count);
        foreach (var pair in properties)
        {
            var (display, kind) = ClassifyValue(pair.Value);
            items.Add(
                new ConsolePropertyItemViewModel(
                    pair.Key,
                    display,
                    kind,
                    item => filterPropertyAction(item.Key, item.ValueDisplay, false),
                    item => filterPropertyAction(item.Key, item.ValueDisplay, true),
                    val => copyTextAction(val, null)));
        }

        return items;
    }

    private static (string Display, ConsolePropertyValueKind Kind) ClassifyValue(object? value) => value switch
    {
        null => ("null", ConsolePropertyValueKind.Null),
        bool b => (b ? "true" : "false", ConsolePropertyValueKind.Boolean),
        string s => (s, ConsolePropertyValueKind.String),
        sbyte or byte or short or ushort or int or uint or long or ulong
            or Int128 or UInt128 or Half or float or double or decimal =>
            (AvaloniaLogMessageFormatter.SafeFormatValue(value), ConsolePropertyValueKind.Number),
        _ => (AvaloniaLogMessageFormatter.SafeFormatValue(value), ConsolePropertyValueKind.Object),
    };
}

internal sealed class ConsoleLogRowViewModel : ObservableObject, IDisposable
{
    private readonly Action<ConsoleLogRowViewModel, bool> _expandedChangedCallback;
    private readonly Action<string, string, bool> _filterPropertyAction;
    private readonly Action<string, CopyFeedbackState?> _copyTextAction;
    private readonly Action<object>? _locateElementAction;
    private readonly ISourceNavigationService? _sourceNavigation;

    private ConsoleTimestampTip? _timestampTip;
    private ConsoleLogDetailViewModel? _detailContent;
    private bool _isExpanded;
    private bool _isDisposed;

    public ConsoleLogRowViewModel(
        DevToolsLogRecord record,
        Action<ConsoleLogRowViewModel, bool> expandedChangedCallback,
        Action<DevToolsLogLevel, bool> filterLevelAction,
        Action<string, bool> filterSourceAction,
        Action<string, bool> filterCategoryAction,
        Action<string, string, bool> filterPropertyAction,
        Action<string, CopyFeedbackState?> copyTextAction,
        Action<object>? locateElementAction,
        bool initiallyExpanded = false,
        ISourceNavigationService? sourceNavigation = null)
    {
        Record = record;
        _expandedChangedCallback = expandedChangedCallback;
        _filterPropertyAction = filterPropertyAction;
        _copyTextAction = copyTextAction;
        _locateElementAction = locateElementAction;
        _sourceNavigation = sourceNavigation;

        TimestampText = (record.LastTimestamp ?? record.Timestamp).ToLocalTime().ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture);
        LevelBadgeText = ConsoleLogExporter.FormatShortLevel(record.Level);
        HasCategory = !string.IsNullOrEmpty(record.Category);
        SourceCategoryText = HasCategory ? $"{record.Source}/{record.Category}" : record.Source;
        SummaryMessage = BuildSummary(record.Message);
        HasException = record.Exception is not null;
        HasProperties = record.Properties is { Count: > 0 };
        PropertiesBadgeText = record.Properties is { Count: > 0 } props ? props.Count.ToString(CultureInfo.InvariantCulture) : string.Empty;
        HasVisualSource = record.VisualSource is { } wr && wr.TryGetTarget(out _);

        ToggleExpandCommand = new RelayCommand(() => IsExpanded = !IsExpanded);
        FilterLevelCommand = new RelayCommand(() => filterLevelAction(Record.Level, false));
        ExcludeLevelCommand = new RelayCommand(() => filterLevelAction(Record.Level, true));
        FilterSourceCommand = new RelayCommand(() => filterSourceAction(Record.Source, false));
        ExcludeSourceCommand = new RelayCommand(() => filterSourceAction(Record.Source, true));
        FilterCategoryCommand = new RelayCommand(
            () =>
            {
                if (!string.IsNullOrEmpty(Record.Category))
                {
                    filterCategoryAction(Record.Category, false);
                }
            },
            () => HasCategory);
        ExcludeCategoryCommand = new RelayCommand(
            () =>
            {
                if (!string.IsNullOrEmpty(Record.Category))
                {
                    filterCategoryAction(Record.Category, true);
                }
            },
            () => HasCategory);
        CopyMessageCommand = new RelayCommand(() => _copyTextAction(Record.Message, null));
        CopyTextCommand = new RelayCommand(() => _copyTextAction(ConsoleLogExporter.ExportSingleAsText(Record), null));
        CopyJsonCommand = new RelayCommand(() => _copyTextAction(ConsoleLogExporter.ExportSingleAsJson(Record), null));
        CopyTimestampCommand = new RelayCommand(() => _copyTextAction(TimestampTip.IsoText, null));
        LocateElementCommand = new RelayCommand(
            () =>
            {
                if (Record.VisualSource is { } targetRef && targetRef.TryGetTarget(out var target))
                {
                    _locateElementAction?.Invoke(target);
                }
            },
            () => Record.VisualSource is { } targetRef && targetRef.TryGetTarget(out _));

        if (initiallyExpanded)
        {
            _isExpanded = true;
            _detailContent = CreateDetail();
        }
    }

    public DevToolsLogRecord Record { get; private set; }

    public long SequenceId => Record.SequenceId;

    public string TimestampText
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public int RepeatCount => Record.RepeatCount;

    public bool IsCoalesced => Record.RepeatCount > 1;

    public string RepeatBadgeText => Humanizer.HumanizeNumber(Record.RepeatCount);

    public string RepeatToolTipText =>
        $"Repeated {Record.RepeatCount.ToString(CultureInfo.InvariantCulture)} consecutive times";

    public DevToolsLogLevel Level => Record.Level;

    public string LevelBadgeText { get; }

    public bool HasCategory { get; }

    public string SourceCategoryText { get; }

    public string SummaryMessage { get; }

    public bool HasException { get; }

    public bool HasProperties { get; }

    public string PropertiesBadgeText { get; }

    public bool HasVisualSource { get; }

    public bool IsVerbose => Level == DevToolsLogLevel.Verbose;

    public bool IsDebug => Level == DevToolsLogLevel.Debug;

    public bool IsInformation => Level == DevToolsLogLevel.Information;

    public bool IsWarning => Level == DevToolsLogLevel.Warning;

    public bool IsError => Level == DevToolsLogLevel.Error;

    public bool IsFatal => Level == DevToolsLogLevel.Fatal;

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (_isDisposed || !SetProperty(ref _isExpanded, value))
            {
                return;
            }

            if (value)
            {
                DetailContent = CreateDetail();
            }
            else
            {
                var oldDetail = _detailContent;
                DetailContent = null;
                oldDetail?.Dispose();
            }

            _expandedChangedCallback(this, value);
        }
    }

    public ConsoleLogDetailViewModel? DetailContent
    {
        get => _detailContent;
        private set => SetProperty(ref _detailContent, value);
    }

    public bool IsFindMatch
    {
        get;
        set => SetProperty(ref field, value);
    }

    public bool IsCurrentFindMatch
    {
        get;
        set => SetProperty(ref field, value);
    }

    public ConsoleTimestampTip TimestampTip =>
        _timestampTip ??= new ConsoleTimestampTip(Record.LastTimestamp ?? Record.Timestamp);

    public ICommand ToggleExpandCommand { get; }

    public ICommand FilterLevelCommand { get; }

    public ICommand ExcludeLevelCommand { get; }

    public ICommand FilterSourceCommand { get; }

    public ICommand ExcludeSourceCommand { get; }

    public ICommand FilterCategoryCommand { get; }

    public ICommand ExcludeCategoryCommand { get; }

    public ICommand CopyMessageCommand { get; }

    public ICommand CopyTextCommand { get; }

    public ICommand CopyJsonCommand { get; }

    public ICommand CopyTimestampCommand { get; }

    public ICommand LocateElementCommand { get; }

    public void UpdateFromCoalesced(DevToolsLogRecord updated)
    {
        Record = updated;
        TimestampText = (updated.LastTimestamp ?? updated.Timestamp).ToLocalTime().ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture);
        _timestampTip = null;
        RaisePropertyChanged(nameof(RepeatCount));
        RaisePropertyChanged(nameof(IsCoalesced));
        RaisePropertyChanged(nameof(RepeatBadgeText));
        RaisePropertyChanged(nameof(RepeatToolTipText));
        RaisePropertyChanged(nameof(TimestampTip));
        _detailContent?.UpdateCoalescedMetadata(updated);
    }

    public void CollapseWithoutNotify()
    {
        if (!_isExpanded)
        {
            return;
        }

        _isExpanded = false;
        var oldDetail = _detailContent;
        _detailContent = null;
        RaisePropertyChanged(nameof(IsExpanded));
        RaisePropertyChanged(nameof(DetailContent));
        oldDetail?.Dispose();
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        var oldDetail = _detailContent;
        _detailContent = null;
        oldDetail?.Dispose();
    }

    private ConsoleLogDetailViewModel CreateDetail() =>
        new(Record, _filterPropertyAction, _copyTextAction, _locateElementAction, _sourceNavigation);

    private static string BuildSummary(string message)
    {
        if (string.IsNullOrEmpty(message))
        {
            return string.Empty;
        }

        return message.IndexOfAny(['\r', '\n']) >= 0 ? message.ReplaceLineEndings(" ↵ ") : message;
    }
}
