using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OpenDevTools.Avalonia.Inspection.Properties;
using OpenDevTools.Avalonia.Inspection.Trees;

namespace OpenDevTools.Avalonia.Services;

internal sealed class DevToolsSettingsService : ObservableObject, IDisposable
{
    public const int MinEventRecorderMaxCount = 100;
    public const int MaxEventRecorderMaxCount = 200_000;
    public const int MinEventRecorderMaxMemoryMegabytes = 0;
    public const int MaxEventRecorderMaxMemoryMegabytes = 512;
    public const int MinConsoleMaxLogCount = 100;
    public const int MaxConsoleMaxLogCount = 200_000;

    private const string DefaultFolderName = "OpenDevTools.Avalonia";
    private const string GlobalSettingsFileName = "settings.json";
    private const int MaxSanitizedProfileLength = 40;
    private static readonly TimeSpan SaveDebounceDelay = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan SaveMaxDelay = TimeSpan.FromSeconds(2);

    private readonly DevToolsOptions _options;
    private readonly string? _fallbackWarning;
    private readonly Lock _saveLock = new();
    private readonly Lock _writeLock = new();
    private readonly DebounceExecutor<ThreadPoolDebounceTimer> _saveDebouncer;
    private bool _isLoading;
    private bool _hasPendingLocalEdits;
    private long _editVersion;
    private bool _hasPendingSave;
    private bool _isDisposed;

    public DevToolsSettingsService(DevToolsOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));

        IsPersistenceEnabled = options.PersistSettings;
        ProfileDisplayName = string.IsNullOrWhiteSpace(options.SettingsProfile) ? "Global (shared)" : options.SettingsProfile.Trim();

        if (IsPersistenceEnabled)
        {
            SettingsFilePath = ResolveSettingsFilePath(options.SettingsDirectory, options.SettingsProfile, out _fallbackWarning);
        }
        else
        {
            SettingsFilePath = string.Empty;
        }

        _saveDebouncer = new DebounceExecutor<ThreadPoolDebounceTimer>(
            FlushPendingSave,
            SaveDebounceDelay,
            SaveMaxDelay);

        Load();
    }

    public bool IsPersistenceEnabled { get; }

    public string SettingsFilePath { get; }

    public string ProfileDisplayName { get; }

    public DevToolsThemePreference Theme
    {
        get;
        set => SetSetting(ref field, value);
    }

    public DevToolsDensity Density
    {
        get;
        set => SetSetting(ref field, value);
    } = DevToolsDensity.Comfortable;

    public bool AlternatingPropertyRows
    {
        get;
        set => SetSetting(ref field, value);
    } = true;

    public bool ShowImplementedInterfaces
    {
        get;
        set => SetSetting(ref field, value);
    } = true;

    public ElementsTreeMode PreferredTreeMode
    {
        get;
        set => SetSetting(ref field, value);
    } = ElementsTreeMode.Hybrid;

    public PropertiesExplorerMode PreferredPropertiesMode
    {
        get;
        set => SetSetting(ref field, value);
    } = PropertiesExplorerMode.DrillIn;

    public double PropertyNameColumnWidth
    {
        get;
        set => SetClampedDouble(
            ref field,
            value,
            DevToolsColumnDefaults.DefaultPropertyNameWidth,
            DevToolsColumnDefaults.MinPropertyNameWidth,
            DevToolsColumnDefaults.MaxPropertyNameWidth);
    } = DevToolsColumnDefaults.DefaultPropertyNameWidth;

    public double PropertyValueColumnWidth
    {
        get;
        set => SetClampedDouble(
            ref field,
            value,
            DevToolsColumnDefaults.DefaultPropertyValueWidth,
            DevToolsColumnDefaults.MinPropertyValueWidth,
            DevToolsColumnDefaults.MaxPropertyValueWidth);
    } = DevToolsColumnDefaults.DefaultPropertyValueWidth;

    public ExternalEditorKind ExternalEditor
    {
        get;
        set => SetSetting(ref field, value);
    } = ExternalEditorKind.AutoDetect;

    [AllowNull]
    public string CustomEditorCommand
    {
        get;
        set => SetSetting(ref field, value ?? string.Empty);
    } = string.Empty;

    [AllowNull]
    public string CustomEditorArguments
    {
        get;
        set => SetSetting(ref field, value ?? "\"{file}:{line}:{column}\"");
    } = "\"{file}:{line}:{column}\"";

    [AllowNull]
    public string CustomEditorUrlTemplate
    {
        get;
        set => SetSetting(ref field, value ?? "vscode://file/{file}:{line}:{column}");
    } = "vscode://file/{file}:{line}:{column}";

    public bool EventRecorderEnabled
    {
        get;
        set => SetSetting(ref field, value);
    } = true;

    public int EventRecorderMaxCount
    {
        get;
        set => SetClampedInt(ref field, value, MinEventRecorderMaxCount, MaxEventRecorderMaxCount);
    } = 10_000;

    public int EventRecorderMaxMemoryMegabytes
    {
        get;
        set => SetClampedInt(ref field, value, MinEventRecorderMaxMemoryMegabytes, MaxEventRecorderMaxMemoryMegabytes);
    } = 16;

    public bool EventRecorderGroupDuplicates
    {
        get;
        set => SetSetting(ref field, value);
    } = true;

    [AllowNull]
    public string EventRecorderCaptureFilter
    {
        get;
        set => SetSetting(ref field, value ?? string.Empty);
    } = string.Empty;

    public TimelineWheelMode TimelineWheelMode
    {
        get;
        set => SetSetting(ref field, value);
    } = TimelineWheelMode.Zoom;

    public double EventTimeColumnWidth
    {
        get;
        set => SetClampedDouble(
            ref field,
            value,
            DevToolsColumnDefaults.DefaultEventTimeWidth,
            DevToolsColumnDefaults.MinEventTimeWidth,
            DevToolsColumnDefaults.MaxEventTimeWidth);
    } = DevToolsColumnDefaults.DefaultEventTimeWidth;

    public double EventNameColumnWidth
    {
        get;
        set => SetClampedDouble(
            ref field,
            value,
            DevToolsColumnDefaults.DefaultEventNameWidth,
            DevToolsColumnDefaults.MinEventNameWidth,
            DevToolsColumnDefaults.MaxEventNameWidth);
    } = DevToolsColumnDefaults.DefaultEventNameWidth;

    public double EventSourceColumnWidth
    {
        get;
        set => SetClampedDouble(
            ref field,
            value,
            DevToolsColumnDefaults.DefaultEventSourceWidth,
            DevToolsColumnDefaults.MinEventSourceWidth,
            DevToolsColumnDefaults.MaxEventSourceWidth);
    } = DevToolsColumnDefaults.DefaultEventSourceWidth;

    public double EventHandledByColumnWidth
    {
        get;
        set => SetClampedDouble(
            ref field,
            value,
            DevToolsColumnDefaults.DefaultEventHandledByWidth,
            DevToolsColumnDefaults.MinEventHandledByWidth,
            DevToolsColumnDefaults.MaxEventHandledByWidth);
    } = DevToolsColumnDefaults.DefaultEventHandledByWidth;

    public double EventDurationColumnWidth
    {
        get;
        set => SetClampedDouble(
            ref field,
            value,
            DevToolsColumnDefaults.DefaultEventDurationWidth,
            DevToolsColumnDefaults.MinEventDurationWidth,
            DevToolsColumnDefaults.MaxEventDurationWidth);
    } = DevToolsColumnDefaults.DefaultEventDurationWidth;

    public int ConsoleMaxLogCount
    {
        get;
        set => SetClampedInt(ref field, value, MinConsoleMaxLogCount, MaxConsoleMaxLogCount);
    } = 10_000;

    public bool ConsoleCaptureAvaloniaLogger
    {
        get;
        set => SetSetting(ref field, value);
    } = true;

    public DevToolsLogLevel ConsoleAvaloniaLoggerMinLevel
    {
        get;
        set => SetSetting(ref field, value);
    } = DevToolsLogLevel.Warning;

    public bool ConsoleCaptureSystemTrace
    {
        get;
        set => SetSetting(ref field, value);
    } = true;

    public bool ConsoleCaptureStandardOutput
    {
        get;
        set => SetSetting(ref field, value);
    }

    public bool ConsoleCaptureUnobservedTaskExceptions
    {
        get;
        set => SetSetting(ref field, value);
    } = true;

    public bool ConsoleGroupDuplicates
    {
        get;
        set => SetSetting(ref field, value);
    } = true;

    [AllowNull]
    public string ConsoleCaptureFilter
    {
        get;
        set => SetSetting(ref field, value ?? string.Empty);
    } = string.Empty;

    public AiExportPreset AiExportPreset
    {
        get;
        set => SetSetting(ref field, value);
    } = AiExportPreset.Standard;

    public AiRedactionMode AiExportRedactionMode
    {
        get;
        set => SetSetting(ref field, value);
    } = AiRedactionMode.Secrets;

    public bool AiExportIncludeSourceContext
    {
        get;
        set => SetSetting(ref field, value);
    }

    public bool IsAccelerateBannerDismissed
    {
        get;
        set => SetSetting(ref field, value);
    }

    public double WindowWidth
    {
        get;
        set => SetClampedDouble(
            ref field,
            value,
            _options.Size.Width.FiniteClamp(
                DevToolsColumnDefaults.DefaultWindowWidth,
                DevToolsColumnDefaults.MinWindowWidth,
                DevToolsColumnDefaults.MaxWindowWidth),
            DevToolsColumnDefaults.MinWindowWidth,
            DevToolsColumnDefaults.MaxWindowWidth);
    } = DevToolsColumnDefaults.DefaultWindowWidth;

    public double WindowHeight
    {
        get;
        set => SetClampedDouble(
            ref field,
            value,
            _options.Size.Height.FiniteClamp(
                DevToolsColumnDefaults.DefaultWindowHeight,
                DevToolsColumnDefaults.MinWindowHeight,
                DevToolsColumnDefaults.MaxWindowHeight),
            DevToolsColumnDefaults.MinWindowHeight,
            DevToolsColumnDefaults.MaxWindowHeight);
    } = DevToolsColumnDefaults.DefaultWindowHeight;

    public bool WindowMaximized
    {
        get;
        set => SetSetting(ref field, value);
    }

    public double ElementsTreePaneRatio
    {
        get;
        set => SetClampedDouble(
            ref field,
            value,
            DevToolsColumnDefaults.DefaultElementsTreePaneRatio,
            DevToolsColumnDefaults.MinElementsTreePaneRatio,
            DevToolsColumnDefaults.MaxElementsTreePaneRatio);
    } = DevToolsColumnDefaults.DefaultElementsTreePaneRatio;

    public double ChangesPreviewPaneWidth
    {
        get;
        set => SetClampedDouble(
            ref field,
            value,
            DevToolsColumnDefaults.DefaultChangesPreviewPaneWidth,
            DevToolsColumnDefaults.MinChangesPreviewPaneWidth,
            DevToolsColumnDefaults.MaxChangesPreviewPaneWidth);
    } = DevToolsColumnDefaults.DefaultChangesPreviewPaneWidth;

    public double EventsWaterfallPaneWidth
    {
        get;
        set => SetClampedDouble(
            ref field,
            value,
            DevToolsColumnDefaults.DefaultEventsWaterfallPaneWidth,
            DevToolsColumnDefaults.MinEventsWaterfallPaneWidth,
            DevToolsColumnDefaults.MaxEventsWaterfallPaneWidth);
    } = DevToolsColumnDefaults.DefaultEventsWaterfallPaneWidth;

    public double ElementEventsWaterfallHeight
    {
        get;
        set => SetClampedDouble(
            ref field,
            value,
            DevToolsColumnDefaults.DefaultElementEventsWaterfallHeight,
            DevToolsColumnDefaults.MinElementEventsWaterfallHeight,
            DevToolsColumnDefaults.MaxElementEventsWaterfallHeight);
    } = DevToolsColumnDefaults.DefaultElementEventsWaterfallHeight;

    public string? StorageWarning
    {
        get;
        private set
        {
            if (SetProperty(ref field, value))
            {
                RaisePropertyChanged(nameof(HasStorageWarning));
            }
        }
    }

    public bool HasStorageWarning => !string.IsNullOrEmpty(StorageWarning);

    public static string ResolveSettingsFilePath(string? settingsDirectory, string? settingsProfile, out string? fallbackWarning)
    {
        fallbackWarning = null;
        string directory;
        if (!string.IsNullOrWhiteSpace(settingsDirectory))
        {
            directory = settingsDirectory.Trim();
        }
        else
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrWhiteSpace(localAppData))
            {
                directory = Path.Combine(localAppData, DefaultFolderName);
            }
            else
            {
                directory = Path.Combine(Path.GetTempPath(), DefaultFolderName);
                fallbackWarning = $"LocalApplicationData is unavailable; using temporary directory '{directory}'.";
            }
        }

        var fileName = BuildSettingsFileName(settingsProfile);
        return Path.Combine(directory, fileName);
    }

    public void Load()
    {
        _saveDebouncer.Cancel();

        DevToolsSettingsData? persistedData = null;
        string? warning = null;
        var shouldLogWarning = false;

        lock (_writeLock)
        {
            if (IsPersistenceEnabled)
            {
                warning = _fallbackWarning;
                try
                {
                    if (string.IsNullOrWhiteSpace(SettingsFilePath))
                    {
                        warning = "Settings file path is empty; settings will remain in memory for this session.";
                        shouldLogWarning = true;
                    }
                    else
                    {
                        var directory = Path.GetDirectoryName(SettingsFilePath);
                        if (!string.IsNullOrWhiteSpace(directory) && File.Exists(directory))
                        {
                            warning = $"Settings path '{directory}' is a file, not a directory; using in-memory defaults.";
                            shouldLogWarning = true;
                        }
                        else if (File.Exists(SettingsFilePath))
                        {
                            var json = File.ReadAllText(SettingsFilePath, Encoding.UTF8);
                            persistedData = JsonSerializer.Deserialize(json, DevToolsSettingsJsonContext.Default.DevToolsSettingsData);
                            if (persistedData is null)
                            {
                                warning = $"Settings file '{SettingsFilePath}' was empty or invalid; using defaults.";
                                shouldLogWarning = true;
                            }
                        }
                        else if (!string.IsNullOrWhiteSpace(directory) && Directory.Exists(directory))
                        {
                            // Probe readability of an existing directory so ACL errors surface immediately as warnings.
                            _ = Directory.EnumerateFileSystemEntries(directory).Take(1).ToList();
                        }
                    }
                }
                catch (Exception ex)
                {
                    warning = $"Could not read settings from '{SettingsFilePath}': {ex.Message}";
                    shouldLogWarning = true;
                }
            }
        }

        lock (_saveLock)
        {
            _isLoading = true;
            _hasPendingSave = false;
            _hasPendingLocalEdits = false;
        }

        try
        {
            ApplyDefaultsFromOptions();
            if (persistedData is not null)
            {
                ApplyPersistedData(persistedData);
            }
        }
        finally
        {
            lock (_saveLock)
            {
                _isLoading = false;
            }
        }

        if (shouldLogWarning && warning is not null)
        {
            SetStorageWarning(warning);
        }
        else
        {
            UpdateStorageWarning(warning);
        }
    }

    public void SaveNow()
    {
        if (!IsPersistenceEnabled)
        {
            return;
        }

        _saveDebouncer.Cancel();
        lock (_saveLock)
        {
            if (_isDisposed)
            {
                return;
            }

            _hasPendingSave = false;
        }

        WriteSettingsToDisk();
    }

    public void FlushPendingSave()
    {
        if (!IsPersistenceEnabled)
        {
            return;
        }

        _saveDebouncer.Cancel();
        bool shouldWrite;
        lock (_saveLock)
        {
            shouldWrite = _hasPendingSave;
            _hasPendingSave = false;
        }

        if (shouldWrite)
        {
            WriteSettingsToDisk();
        }
    }

    public void RetryStorage()
    {
        bool hasPending;
        lock (_saveLock)
        {
            hasPending = _hasPendingLocalEdits;
        }

        if (hasPending)
        {
            SaveNow();
        }
        else
        {
            Load();
        }
    }

    public void ResetToDefaults()
    {
        _saveDebouncer.Cancel();
        lock (_saveLock)
        {
            _isLoading = true;
        }

        try
        {
            ApplyDefaultsFromOptions();
        }
        finally
        {
            lock (_saveLock)
            {
                _isLoading = false;
                _hasPendingLocalEdits = true;
                _editVersion++;
                _hasPendingSave = false;
            }
        }

        if (IsPersistenceEnabled)
        {
            SaveNow();
        }
    }

    public void Dispose()
    {
        lock (_saveLock)
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
        }

        _saveDebouncer.Dispose();
        FlushPendingSave();

        if (IsPersistenceEnabled)
        {
            // Wait for any in-flight background timer write to finish before returning.
            lock (_writeLock)
            {
            }
        }
    }

    private void ApplyDefaultsFromOptions()
    {
        var eventRecorderOptions = _options.EventRecorder ?? new EventRecorderOptions();
        var consoleOptions = _options.Console ?? new ConsoleOptions();
        var aiExportOptions = _options.AiExport ?? new AiExportOptions();

        Theme = ResolveThemePreference(_options.ThemeVariant);
        Density = DevToolsDensity.Comfortable;
        AlternatingPropertyRows = true;
        ShowImplementedInterfaces = _options.ShowImplementedInterfaces;
        PreferredTreeMode = ElementsTreeMode.Hybrid;
        PreferredPropertiesMode = PropertiesExplorerMode.DrillIn;
        PropertyNameColumnWidth = DevToolsColumnDefaults.DefaultPropertyNameWidth;
        PropertyValueColumnWidth = DevToolsColumnDefaults.DefaultPropertyValueWidth;
        ExternalEditor = ExternalEditorKind.AutoDetect;
        CustomEditorCommand = string.Empty;
        CustomEditorArguments = "\"{file}:{line}:{column}\"";
        CustomEditorUrlTemplate = "vscode://file/{file}:{line}:{column}";
        EventRecorderCaptureFilter = eventRecorderOptions.CaptureFilter;
        EventRecorderGroupDuplicates = eventRecorderOptions.GroupDuplicates;
        EventRecorderMaxCount = eventRecorderOptions.MaxEventCount;
        EventRecorderMaxMemoryMegabytes = eventRecorderOptions.MaxMemoryMegabytes;
        EventRecorderEnabled = eventRecorderOptions.Enabled;
        TimelineWheelMode = TimelineWheelMode.Zoom;
        EventTimeColumnWidth = DevToolsColumnDefaults.DefaultEventTimeWidth;
        EventNameColumnWidth = DevToolsColumnDefaults.DefaultEventNameWidth;
        EventSourceColumnWidth = DevToolsColumnDefaults.DefaultEventSourceWidth;
        EventHandledByColumnWidth = DevToolsColumnDefaults.DefaultEventHandledByWidth;
        EventDurationColumnWidth = DevToolsColumnDefaults.DefaultEventDurationWidth;
        ConsoleCaptureFilter = consoleOptions.CaptureFilter;
        ConsoleAvaloniaLoggerMinLevel = Enum.IsDefined(consoleOptions.AvaloniaLoggerMinLevel) ?
            consoleOptions.AvaloniaLoggerMinLevel :
            DevToolsLogLevel.Warning;
        ConsoleGroupDuplicates = consoleOptions.GroupConsecutiveDuplicates;
        ConsoleMaxLogCount = consoleOptions.MaxLogCount;
        ConsoleCaptureAvaloniaLogger = consoleOptions.CaptureAvaloniaLogger;
        ConsoleCaptureSystemTrace = consoleOptions.CaptureSystemTrace;
        ConsoleCaptureStandardOutput = consoleOptions.CaptureStandardOutput;
        ConsoleCaptureUnobservedTaskExceptions = consoleOptions.CaptureUnobservedTaskExceptions;
        AiExportPreset = Enum.IsDefined(aiExportOptions.DefaultPreset)
            ? aiExportOptions.DefaultPreset
            : AiExportPreset.Standard;
        AiExportRedactionMode = Enum.IsDefined(aiExportOptions.RedactionMode)
            ? aiExportOptions.RedactionMode
            : AiRedactionMode.Secrets;
        AiExportIncludeSourceContext = aiExportOptions.IncludeSourceContext;
        IsAccelerateBannerDismissed = false;
        WindowWidth = _options.Size.Width.FiniteClamp(
            DevToolsColumnDefaults.DefaultWindowWidth,
            DevToolsColumnDefaults.MinWindowWidth,
            DevToolsColumnDefaults.MaxWindowWidth);
        WindowHeight = _options.Size.Height.FiniteClamp(
            DevToolsColumnDefaults.DefaultWindowHeight,
            DevToolsColumnDefaults.MinWindowHeight,
            DevToolsColumnDefaults.MaxWindowHeight);
        WindowMaximized = false;
        ElementsTreePaneRatio = DevToolsColumnDefaults.DefaultElementsTreePaneRatio;
        ChangesPreviewPaneWidth = DevToolsColumnDefaults.DefaultChangesPreviewPaneWidth;
        EventsWaterfallPaneWidth = DevToolsColumnDefaults.DefaultEventsWaterfallPaneWidth;
        ElementEventsWaterfallHeight = DevToolsColumnDefaults.DefaultElementEventsWaterfallHeight;
    }

    private void ApplyPersistedData(DevToolsSettingsData data)
    {
        if (data.Theme is { } theme && Enum.IsDefined(theme))
        {
            Theme = theme;
        }

        if (data.Density is { } density && Enum.IsDefined(density))
        {
            Density = density;
        }

        if (data.AlternatingPropertyRows is { } altRows)
        {
            AlternatingPropertyRows = altRows;
        }

        if (data.ShowImplementedInterfaces is { } showInterfaces)
        {
            ShowImplementedInterfaces = showInterfaces;
        }

        if (data.PreferredTreeMode is { } treeMode && Enum.IsDefined(treeMode))
        {
            PreferredTreeMode = treeMode;
        }

        if (data.PreferredPropertiesMode is { } propsMode && Enum.IsDefined(propsMode))
        {
            PreferredPropertiesMode = propsMode;
        }

        if (data.PropertyNameColumnWidth is { } colWidth)
        {
            PropertyNameColumnWidth = colWidth;
        }

        if (data.PropertyValueColumnWidth is { } valColWidth)
        {
            PropertyValueColumnWidth = valColWidth;
        }

        if (data.ExternalEditor is { } editor && Enum.IsDefined(editor))
        {
            ExternalEditor = editor;
        }

        if (data.CustomEditorCommand is { } customCommand)
        {
            CustomEditorCommand = customCommand;
        }

        if (data.CustomEditorArguments is { } customArgs)
        {
            CustomEditorArguments = customArgs;
        }

        if (data.CustomEditorUrlTemplate is { } customUrlTemplate)
        {
            CustomEditorUrlTemplate = customUrlTemplate;
        }

        if (data.EventRecorderCaptureFilter is { } eventCaptureFilter)
        {
            EventRecorderCaptureFilter = eventCaptureFilter;
        }

        if (data.EventRecorderGroupDuplicates is { } groupDuplicates)
        {
            EventRecorderGroupDuplicates = groupDuplicates;
        }

        if (data.EventRecorderMaxCount is { } recorderMaxCount)
        {
            EventRecorderMaxCount = recorderMaxCount;
        }

        if (data.EventRecorderMaxMemoryMegabytes is { } recorderMaxMemory)
        {
            EventRecorderMaxMemoryMegabytes = recorderMaxMemory;
        }

        if (data.EventRecorderEnabled is { } recorderEnabled)
        {
            EventRecorderEnabled = recorderEnabled;
        }

        if (data.TimelineWheelMode is { } timelineWheelMode && Enum.IsDefined(timelineWheelMode))
        {
            TimelineWheelMode = timelineWheelMode;
        }

        if (data.EventTimeColumnWidth is { } eventTimeWidth)
        {
            EventTimeColumnWidth = eventTimeWidth;
        }

        if (data.EventNameColumnWidth is { } eventNameWidth)
        {
            EventNameColumnWidth = eventNameWidth;
        }

        if (data.EventSourceColumnWidth is { } eventSourceWidth)
        {
            EventSourceColumnWidth = eventSourceWidth;
        }

        if (data.EventHandledByColumnWidth is { } eventHandledByWidth)
        {
            EventHandledByColumnWidth = eventHandledByWidth;
        }

        if (data.EventDurationColumnWidth is { } eventDurationWidth)
        {
            EventDurationColumnWidth = eventDurationWidth;
        }

        if (data.ConsoleCaptureFilter is { } consoleCaptureFilter)
        {
            ConsoleCaptureFilter = consoleCaptureFilter;
        }

        if (data.ConsoleAvaloniaLoggerMinLevel is { } avaloniaMinLevel && Enum.IsDefined(avaloniaMinLevel))
        {
            ConsoleAvaloniaLoggerMinLevel = avaloniaMinLevel;
        }

        if (data.ConsoleGroupDuplicates is { } consoleGroupDuplicates)
        {
            ConsoleGroupDuplicates = consoleGroupDuplicates;
        }

        if (data.ConsoleMaxLogCount is { } consoleMaxLogCount)
        {
            ConsoleMaxLogCount = consoleMaxLogCount;
        }

        if (data.ConsoleCaptureAvaloniaLogger is { } captureAvaloniaLogger)
        {
            ConsoleCaptureAvaloniaLogger = captureAvaloniaLogger;
        }

        if (data.ConsoleCaptureSystemTrace is { } captureSystemTrace)
        {
            ConsoleCaptureSystemTrace = captureSystemTrace;
        }

        if (data.ConsoleCaptureStandardOutput is { } captureStdOut)
        {
            ConsoleCaptureStandardOutput = captureStdOut;
        }

        if (data.ConsoleCaptureUnobservedTaskExceptions is { } captureTaskExceptions)
        {
            ConsoleCaptureUnobservedTaskExceptions = captureTaskExceptions;
        }

        if (data.AiExportPreset is { } aiPreset && Enum.IsDefined(aiPreset))
        {
            AiExportPreset = aiPreset;
        }

        if (data.AiExportRedactionMode is { } aiRedaction && Enum.IsDefined(aiRedaction))
        {
            AiExportRedactionMode = aiRedaction;
        }

        if (data.AiExportIncludeSourceContext is { } aiIncludeSource)
        {
            AiExportIncludeSourceContext = aiIncludeSource;
        }

        if (data.IsAccelerateBannerDismissed is { } dismissed)
        {
            IsAccelerateBannerDismissed = dismissed;
        }

        if (data.WindowWidth is { } windowWidth)
        {
            WindowWidth = windowWidth;
        }

        if (data.WindowHeight is { } windowHeight)
        {
            WindowHeight = windowHeight;
        }

        if (data.WindowMaximized is { } windowMaximized)
        {
            WindowMaximized = windowMaximized;
        }

        if (data.ElementsTreePaneRatio is { } elementsRatio)
        {
            ElementsTreePaneRatio = elementsRatio;
        }

        if (data.ChangesPreviewPaneWidth is { } changesWidth)
        {
            ChangesPreviewPaneWidth = changesWidth;
        }

        if (data.EventsWaterfallPaneWidth is { } eventsWaterfallWidth)
        {
            EventsWaterfallPaneWidth = eventsWaterfallWidth;
        }

        if (data.ElementEventsWaterfallHeight is { } elementEventsHeight)
        {
            ElementEventsWaterfallHeight = elementEventsHeight;
        }
    }

    private void SetClampedInt(
        ref int backingField,
        int value,
        int min,
        int max,
        [CallerMemberName] string? propertyName = null)
    {
        var clamped = Math.Clamp(value, min, max);
        SetSetting(ref backingField, clamped, propertyName);
    }

    private void SetClampedDouble(
        ref double backingField,
        double value,
        double defaultValue,
        double min,
        double max,
        [CallerMemberName] string? propertyName = null)
    {
        var clamped = value.FiniteClamp(defaultValue, min, max);
        var shouldSchedule = false;
        lock (_saveLock)
        {
            if (Math.Abs(backingField - clamped) < 0.01)
            {
                return;
            }

            backingField = clamped;
            if (!_isLoading && !_isDisposed)
            {
                _hasPendingLocalEdits = true;
                _editVersion++;
                shouldSchedule = true;
            }
        }

        RaisePropertyChanged(propertyName);
        if (shouldSchedule)
        {
            ScheduleSave();
        }
    }

    private void SetSetting<T>(ref T backingField, T value, [CallerMemberName] string? propertyName = null)
    {
        var shouldSchedule = false;
        lock (_saveLock)
        {
            if (EqualityComparer<T>.Default.Equals(backingField, value))
            {
                return;
            }

            backingField = value;
            if (!_isLoading && !_isDisposed)
            {
                _hasPendingLocalEdits = true;
                _editVersion++;
                shouldSchedule = true;
            }
        }

        RaisePropertyChanged(propertyName);
        if (shouldSchedule)
        {
            ScheduleSave();
        }
    }

    private void ScheduleSave()
    {
        if (!IsPersistenceEnabled)
        {
            return;
        }

        lock (_saveLock)
        {
            if (_isDisposed)
            {
                return;
            }

            _hasPendingSave = true;
        }

        _saveDebouncer.Trigger();
    }

    private void WriteSettingsToDisk()
    {
        lock (_writeLock)
        {
            if (string.IsNullOrWhiteSpace(SettingsFilePath))
            {
                SetStorageWarning("Settings file path is empty; settings cannot be saved.");
                return;
            }

            string? tmpPath = null;
            try
            {
                var directory = Path.GetDirectoryName(SettingsFilePath);
                if (!string.IsNullOrWhiteSpace(directory))
                {
                    if (File.Exists(directory))
                    {
                        SetStorageWarning($"Settings path '{directory}' is a file, not a directory; changes kept in memory only.");
                        return;
                    }

                    Directory.CreateDirectory(directory);
                }

                long capturedVersion;
                DevToolsSettingsData data;
                lock (_saveLock)
                {
                    capturedVersion = _editVersion;
                    data = new DevToolsSettingsData
                    {
                        SchemaVersion = 1,
                        Theme = Theme,
                        Density = Density,
                        AlternatingPropertyRows = AlternatingPropertyRows,
                        ShowImplementedInterfaces = ShowImplementedInterfaces,
                        PreferredTreeMode = PreferredTreeMode,
                        PreferredPropertiesMode = PreferredPropertiesMode,
                        PropertyNameColumnWidth = PropertyNameColumnWidth,
                        PropertyValueColumnWidth = PropertyValueColumnWidth,
                        ExternalEditor = ExternalEditor,
                        CustomEditorCommand = CustomEditorCommand,
                        CustomEditorArguments = CustomEditorArguments,
                        CustomEditorUrlTemplate = CustomEditorUrlTemplate,
                        EventRecorderEnabled = EventRecorderEnabled,
                        EventRecorderMaxCount = EventRecorderMaxCount,
                        EventRecorderMaxMemoryMegabytes = EventRecorderMaxMemoryMegabytes,
                        EventRecorderGroupDuplicates = EventRecorderGroupDuplicates,
                        EventRecorderCaptureFilter = EventRecorderCaptureFilter,
                        TimelineWheelMode = TimelineWheelMode,
                        EventTimeColumnWidth = EventTimeColumnWidth,
                        EventNameColumnWidth = EventNameColumnWidth,
                        EventSourceColumnWidth = EventSourceColumnWidth,
                        EventHandledByColumnWidth = EventHandledByColumnWidth,
                        EventDurationColumnWidth = EventDurationColumnWidth,
                        ConsoleMaxLogCount = ConsoleMaxLogCount,
                        ConsoleCaptureAvaloniaLogger = ConsoleCaptureAvaloniaLogger,
                        ConsoleAvaloniaLoggerMinLevel = ConsoleAvaloniaLoggerMinLevel,
                        ConsoleCaptureSystemTrace = ConsoleCaptureSystemTrace,
                        ConsoleCaptureStandardOutput = ConsoleCaptureStandardOutput,
                        ConsoleCaptureUnobservedTaskExceptions = ConsoleCaptureUnobservedTaskExceptions,
                        ConsoleGroupDuplicates = ConsoleGroupDuplicates,
                        ConsoleCaptureFilter = ConsoleCaptureFilter,
                        AiExportPreset = AiExportPreset,
                        AiExportRedactionMode = AiExportRedactionMode,
                        AiExportIncludeSourceContext = AiExportIncludeSourceContext,
                        IsAccelerateBannerDismissed = IsAccelerateBannerDismissed,
                        WindowWidth = WindowWidth,
                        WindowHeight = WindowHeight,
                        WindowMaximized = WindowMaximized,
                        ElementsTreePaneRatio = ElementsTreePaneRatio,
                        ChangesPreviewPaneWidth = ChangesPreviewPaneWidth,
                        EventsWaterfallPaneWidth = EventsWaterfallPaneWidth,
                        ElementEventsWaterfallHeight = ElementEventsWaterfallHeight,
                    };
                }

                var json = JsonSerializer.Serialize(data, DevToolsSettingsJsonContext.Default.DevToolsSettingsData);
                tmpPath = $"{SettingsFilePath}.{Guid.NewGuid():N}.tmp";
                File.WriteAllText(tmpPath, json, Encoding.UTF8);
                File.Move(tmpPath, SettingsFilePath, overwrite: true);
                tmpPath = null;

                lock (_saveLock)
                {
                    if (_editVersion == capturedVersion)
                    {
                        _hasPendingLocalEdits = false;
                    }
                }

                UpdateStorageWarning(_fallbackWarning);
            }
            catch (Exception ex)
            {
                if (tmpPath is not null)
                {
                    try
                    {
                        File.Delete(tmpPath);
                    }
                    catch
                    {
                        // Ignore cleanup failures for temporary files.
                    }
                }

                SetStorageWarning($"Could not save settings to '{SettingsFilePath}': {ex.Message}");
            }
        }
    }

    private void SetStorageWarning(string message)
    {
        UpdateStorageWarning(message);
        Trace.TraceWarning($"[OpenDevTools.Avalonia] {message}");
    }

    private void UpdateStorageWarning(string? message)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            lock (_saveLock)
            {
                if (_isDisposed)
                {
                    return;
                }
            }

            StorageWarning = message;
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            lock (_saveLock)
            {
                if (_isDisposed)
                {
                    return;
                }
            }

            StorageWarning = message;
        });
    }

    private static DevToolsThemePreference ResolveThemePreference(ThemeVariant? variant)
    {
        if (variant == ThemeVariant.Dark)
        {
            return DevToolsThemePreference.Dark;
        }

        if (variant == ThemeVariant.Light)
        {
            return DevToolsThemePreference.Light;
        }

        return DevToolsThemePreference.System;
    }

    private static string BuildSettingsFileName(string? settingsProfile)
    {
        if (string.IsNullOrWhiteSpace(settingsProfile))
        {
            return GlobalSettingsFileName;
        }

        var trimmed = settingsProfile.Trim();
        var invalidChars = Path.GetInvalidFileNameChars();
        var builder = new StringBuilder(trimmed.Length);
        var wasModified = false;

        foreach (var ch in trimmed)
        {
            if (ch is '/' or '\\' || char.IsWhiteSpace(ch) || Array.IndexOf(invalidChars, ch) >= 0)
            {
                builder.Append('_');
                wasModified = true;
            }
            else
            {
                builder.Append(ch);
            }
        }

        var sanitized = builder.ToString().Trim('.', '_');
        if (sanitized.Length == 0 || wasModified || sanitized.Length > MaxSanitizedProfileLength
            || !string.Equals(sanitized, trimmed, StringComparison.Ordinal))
        {
            if (sanitized.Length > MaxSanitizedProfileLength)
            {
                sanitized = sanitized[..MaxSanitizedProfileLength].TrimEnd('.', '_');
            }

            var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(trimmed));
            var hashSuffix = Convert.ToHexString(hashBytes.AsSpan(0, 4)).ToLowerInvariant();
            sanitized = sanitized.Length == 0 ? hashSuffix : $"{sanitized}-{hashSuffix}";
        }

        return $"settings.{sanitized}.json";
    }
}
