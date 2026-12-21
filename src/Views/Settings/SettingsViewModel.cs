using Avalonia.Input.Platform;
using Avalonia.Rendering;
using OpenDevTools.Avalonia.Inspection.Properties;
using OpenDevTools.Avalonia.Inspection.Trees;
using OpenDevTools.Avalonia.Services;
using OpenDevTools.Avalonia.Services.SourceMapping;

namespace OpenDevTools.Avalonia.Views.Settings;

internal sealed class SettingsViewModel : ObservableObject, IDisposable
{
    private readonly DevToolsSession _session;
    private readonly Func<IClipboard?> _clipboardProvider;
    private readonly CompositeDisposable _subscriptions = new();
    private bool _isDisposed;

    public SettingsViewModel(DevToolsSession session, Func<IClipboard?> clipboardProvider)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _clipboardProvider = clipboardProvider ?? throw new ArgumentNullException(nameof(clipboardProvider));

        CopySettingsPathCommand = new RelayCommand(CopySettingsPath, () => !string.IsNullOrEmpty(SettingsFilePath));
        RetryStorageCommand = new RelayCommand(() => Settings.RetryStorage());
        ResetToDefaultsCommand = new RelayCommand(() => Settings.ResetToDefaults());

        ExternalEditorOptions =
        [
            new ExternalEditorOption(ExternalEditorKind.AutoDetect, "Auto-detect"),
            new ExternalEditorOption(ExternalEditorKind.Rider, "JetBrains Rider"),
            new ExternalEditorOption(ExternalEditorKind.VisualStudioCode, "VS Code"),
            new ExternalEditorOption(ExternalEditorKind.Cursor, "Cursor"),
            new ExternalEditorOption(ExternalEditorKind.VisualStudio, "Visual Studio"),
            new ExternalEditorOption(ExternalEditorKind.SystemDefault, "System Default"),
            new ExternalEditorOption(ExternalEditorKind.Custom, "Custom Command"),
            new ExternalEditorOption(ExternalEditorKind.CustomUrl, "Custom URL"),
        ];

        CustomUrlPresets =
        [
            new UrlTemplatePreset("VS Code", "vscode://file/{file}:{line}:{column}"),
            new UrlTemplatePreset("Cursor", "cursor://file/{file}:{line}:{column}"),
            new UrlTemplatePreset("Windsurf", "windsurf://file/{file}:{line}:{column}"),
            new UrlTemplatePreset("Zed", "zed://file/{file}:{line}:{column}"),
        ];

        ApplyUrlTemplatePresetCommand = new RelayCommand<string>(template =>
        {
            if (!string.IsNullOrWhiteSpace(template))
            {
                CustomEditorUrlTemplate = template;
            }
        });

        EventRecorderMaxCountOptions = BuildMaxCountOptions(Settings.EventRecorderMaxCount);
        EventRecorderMaxMemoryOptions = BuildMaxMemoryOptions(Settings.EventRecorderMaxMemoryMegabytes);
        ConsoleMaxLogCountOptions = BuildConsoleMaxCountOptions(Settings.ConsoleMaxLogCount);
        ConsoleAvaloniaMinLevelOptions =
        [
            new LogLevelOption(DevToolsLogLevel.Verbose, "Verbose"),
            new LogLevelOption(DevToolsLogLevel.Debug, "Debug"),
            new LogLevelOption(DevToolsLogLevel.Information, "Information"),
            new LogLevelOption(DevToolsLogLevel.Warning, "Warning"),
            new LogLevelOption(DevToolsLogLevel.Error, "Error"),
            new LogLevelOption(DevToolsLogLevel.Fatal, "Fatal"),
        ];

        _subscriptions.SubscribePropertyChanged(Settings, OnSettingsPropertyChanged);
    }

    public DevToolsSettingsService Settings => _session.Settings;

    public DevToolsThemePreference Theme
    {
        get => Settings.Theme;
        set => Settings.Theme = value;
    }

    public DevToolsDensity Density
    {
        get => Settings.Density;
        set => Settings.Density = value;
    }

    public bool AlternatingPropertyRows
    {
        get => Settings.AlternatingPropertyRows;
        set => Settings.AlternatingPropertyRows = value;
    }

    public bool ShowImplementedInterfaces
    {
        get => Settings.ShowImplementedInterfaces;
        set => Settings.ShowImplementedInterfaces = value;
    }

    public ElementsTreeMode PreferredTreeMode
    {
        get => Settings.PreferredTreeMode;
        set => Settings.PreferredTreeMode = value;
    }

    public PropertiesExplorerMode PreferredPropertiesMode
    {
        get => Settings.PreferredPropertiesMode;
        set => Settings.PreferredPropertiesMode = value;
    }

    public bool ShowFpsOverlay
    {
        get => GetDebugOverlay(RendererDebugOverlays.Fps);
        set => SetDebugOverlay(RendererDebugOverlays.Fps, value);
    }

    public bool ShowDirtyRectsOverlay
    {
        get => GetDebugOverlay(RendererDebugOverlays.DirtyRects);
        set => SetDebugOverlay(RendererDebugOverlays.DirtyRects, value);
    }

    public bool ShowLayoutTimeGraphOverlay
    {
        get => GetDebugOverlay(RendererDebugOverlays.LayoutTimeGraph);
        set => SetDebugOverlay(RendererDebugOverlays.LayoutTimeGraph, value);
    }

    public bool ShowRenderTimeGraphOverlay
    {
        get => GetDebugOverlay(RendererDebugOverlays.RenderTimeGraph);
        set => SetDebugOverlay(RendererDebugOverlays.RenderTimeGraph, value);
    }

    public IReadOnlyList<ExternalEditorOption> ExternalEditorOptions { get; }

    public IReadOnlyList<UrlTemplatePreset> CustomUrlPresets { get; }

    public ICommand ApplyUrlTemplatePresetCommand { get; }

    public ExternalEditorOption? SelectedExternalEditor
    {
        get => ExternalEditorOptions.FirstOrDefault(option => option.Kind == Settings.ExternalEditor);
        set
        {
            if (value is not null && Settings.ExternalEditor != value.Kind)
            {
                Settings.ExternalEditor = value.Kind;
            }
        }
    }

    public bool IsCustomEditorSelected => Settings.ExternalEditor == ExternalEditorKind.Custom;

    public bool IsCustomUrlSelected => Settings.ExternalEditor == ExternalEditorKind.CustomUrl;

    public bool HasCustomEditorDetails => IsCustomEditorSelected || IsCustomUrlSelected;

    public string CustomEditorCommand
    {
        get => Settings.CustomEditorCommand;
        set => Settings.CustomEditorCommand = value;
    }

    public string CustomEditorArguments
    {
        get => Settings.CustomEditorArguments;
        set => Settings.CustomEditorArguments = value;
    }

    public string CustomEditorUrlTemplate
    {
        get => Settings.CustomEditorUrlTemplate;
        set => Settings.CustomEditorUrlTemplate = value;
    }

    public bool HasCustomUrlWarning => IsCustomUrlSelected && !SourceNavigationService.IsValidUrlTemplate(CustomEditorUrlTemplate);

    public EventRecorderMode EventRecorderMode
    {
        get => Settings.EventRecorderMode;
        set => Settings.EventRecorderMode = value;
    }

    public bool EventRecorderCaptureHighFrequency
    {
        get => Settings.EventRecorderCaptureHighFrequency;
        set => Settings.EventRecorderCaptureHighFrequency = value;
    }

    public TimelineWheelMode TimelineWheelMode
    {
        get => Settings.TimelineWheelMode;
        set => Settings.TimelineWheelMode = value;
    }

    public IReadOnlyList<IntSettingOption> EventRecorderMaxCountOptions { get; private set; }

    public IntSettingOption? SelectedEventRecorderMaxCount
    {
        get => EventRecorderMaxCountOptions.FirstOrDefault(option => option.Value == Settings.EventRecorderMaxCount);
        set
        {
            if (value is not null && Settings.EventRecorderMaxCount != value.Value)
            {
                Settings.EventRecorderMaxCount = value.Value;
            }
        }
    }

    public IReadOnlyList<IntSettingOption> EventRecorderMaxMemoryOptions { get; private set; }

    public IntSettingOption? SelectedEventRecorderMaxMemory
    {
        get => EventRecorderMaxMemoryOptions.FirstOrDefault(option => option.Value == Settings.EventRecorderMaxMemoryMegabytes);
        set
        {
            if (value is not null && Settings.EventRecorderMaxMemoryMegabytes != value.Value)
            {
                Settings.EventRecorderMaxMemoryMegabytes = value.Value;
            }
        }
    }

    public bool ConsoleCaptureAvaloniaLogger
    {
        get => Settings.ConsoleCaptureAvaloniaLogger;
        set => Settings.ConsoleCaptureAvaloniaLogger = value;
    }

    public bool ConsoleCaptureSystemTrace
    {
        get => Settings.ConsoleCaptureSystemTrace;
        set => Settings.ConsoleCaptureSystemTrace = value;
    }

    public bool ConsoleCaptureStandardOutput
    {
        get => Settings.ConsoleCaptureStandardOutput;
        set => Settings.ConsoleCaptureStandardOutput = value;
    }

    public bool ConsoleCaptureUnobservedTaskExceptions
    {
        get => Settings.ConsoleCaptureUnobservedTaskExceptions;
        set => Settings.ConsoleCaptureUnobservedTaskExceptions = value;
    }

    public bool ConsoleAutoScroll
    {
        get => Settings.ConsoleAutoScroll;
        set => Settings.ConsoleAutoScroll = value;
    }

    public bool ConsoleGroupDuplicates
    {
        get => Settings.ConsoleGroupDuplicates;
        set => Settings.ConsoleGroupDuplicates = value;
    }

    public IReadOnlyList<IntSettingOption> ConsoleMaxLogCountOptions { get; private set; }

    public IntSettingOption? SelectedConsoleMaxLogCount
    {
        get => ConsoleMaxLogCountOptions.FirstOrDefault(option => option.Value == Settings.ConsoleMaxLogCount);
        set
        {
            if (value is not null && Settings.ConsoleMaxLogCount != value.Value)
            {
                Settings.ConsoleMaxLogCount = value.Value;
            }
        }
    }

    public IReadOnlyList<LogLevelOption> ConsoleAvaloniaMinLevelOptions { get; }

    public LogLevelOption? SelectedConsoleAvaloniaMinLevel
    {
        get => ConsoleAvaloniaMinLevelOptions.FirstOrDefault(option => option.Level == Settings.ConsoleAvaloniaLoggerMinLevel);
        set
        {
            if (value is not null && Settings.ConsoleAvaloniaLoggerMinLevel != value.Level)
            {
                Settings.ConsoleAvaloniaLoggerMinLevel = value.Level;
            }
        }
    }

    public string DetectedEditorHint => $"Detected: {_session.SourceNavigationService.DetectedEditorDisplayName}";

    public string ProfileDisplayName => Settings.ProfileDisplayName;

    public bool IsPersistenceEnabled => Settings.IsPersistenceEnabled;

    public string StorageStatusText => IsPersistenceEnabled ? "Persistent (JSON)" : "In-memory only (PersistSettings = false)";

    public string SettingsFilePath => Settings.SettingsFilePath;

    public string? StorageWarning => Settings.StorageWarning;

    public bool HasStorageWarning => Settings.HasStorageWarning;

    public ICommand CopySettingsPathCommand { get; }

    public ICommand RetryStorageCommand { get; }

    public ICommand ResetToDefaultsCommand { get; }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        _subscriptions.Dispose();
    }

    private void CopySettingsPath()
    {
        if (string.IsNullOrEmpty(SettingsFilePath))
        {
            return;
        }

        _clipboardProvider()?.SetTextAsync(SettingsFilePath).Detach("Failed to copy settings file path.");
    }

    private bool GetDebugOverlay(RendererDebugOverlays overlay)
    {
        var roots = _session.RootRegistry.HostTopLevels;
        return roots.Count > 0 && (roots[0].RendererDiagnostics.DebugOverlays & overlay) != 0;
    }

    private void SetDebugOverlay(RendererDebugOverlays overlay, bool enabled)
    {
        foreach (var topLevel in _session.RootRegistry.HostTopLevels)
        {
            var current = topLevel.RendererDiagnostics.DebugOverlays;
            topLevel.RendererDiagnostics.DebugOverlays = enabled ? current | overlay : current & ~overlay;
        }

        RaisePropertyChanged(nameof(ShowFpsOverlay));
        RaisePropertyChanged(nameof(ShowDirtyRectsOverlay));
        RaisePropertyChanged(nameof(ShowLayoutTimeGraphOverlay));
        RaisePropertyChanged(nameof(ShowRenderTimeGraphOverlay));
    }

    private void OnSettingsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not null)
        {
            RaisePropertyChanged(e.PropertyName);
        }

        if (e.PropertyName == nameof(DevToolsSettingsService.ExternalEditor))
        {
            RaisePropertyChanged(nameof(SelectedExternalEditor));
            RaisePropertyChanged(nameof(IsCustomEditorSelected));
            RaisePropertyChanged(nameof(IsCustomUrlSelected));
            RaisePropertyChanged(nameof(HasCustomEditorDetails));
            RaisePropertyChanged(nameof(HasCustomUrlWarning));
        }
        else if (e.PropertyName == nameof(DevToolsSettingsService.CustomEditorUrlTemplate))
        {
            RaisePropertyChanged(nameof(HasCustomUrlWarning));
        }
        else if (e.PropertyName == nameof(DevToolsSettingsService.EventRecorderMaxCount))
        {
            if (EventRecorderMaxCountOptions.All(option => option.Value != Settings.EventRecorderMaxCount))
            {
                EventRecorderMaxCountOptions = BuildMaxCountOptions(Settings.EventRecorderMaxCount);
                RaisePropertyChanged(nameof(EventRecorderMaxCountOptions));
            }

            RaisePropertyChanged(nameof(SelectedEventRecorderMaxCount));
        }
        else if (e.PropertyName == nameof(DevToolsSettingsService.EventRecorderMaxMemoryMegabytes))
        {
            if (EventRecorderMaxMemoryOptions.All(option => option.Value != Settings.EventRecorderMaxMemoryMegabytes))
            {
                EventRecorderMaxMemoryOptions = BuildMaxMemoryOptions(Settings.EventRecorderMaxMemoryMegabytes);
                RaisePropertyChanged(nameof(EventRecorderMaxMemoryOptions));
            }

            RaisePropertyChanged(nameof(SelectedEventRecorderMaxMemory));
        }
        else if (e.PropertyName == nameof(DevToolsSettingsService.ConsoleMaxLogCount))
        {
            if (ConsoleMaxLogCountOptions.All(option => option.Value != Settings.ConsoleMaxLogCount))
            {
                ConsoleMaxLogCountOptions = BuildConsoleMaxCountOptions(Settings.ConsoleMaxLogCount);
                RaisePropertyChanged(nameof(ConsoleMaxLogCountOptions));
            }

            RaisePropertyChanged(nameof(SelectedConsoleMaxLogCount));
        }
        else if (e.PropertyName == nameof(DevToolsSettingsService.ConsoleAvaloniaLoggerMinLevel))
        {
            RaisePropertyChanged(nameof(SelectedConsoleAvaloniaMinLevel));
        }
    }

    private static IReadOnlyList<IntSettingOption> BuildMaxCountOptions(int currentValue)
    {
        int[] presets = [2_000, 10_000, 25_000, 50_000];
        var options = new List<IntSettingOption>(presets.Length + 1);
        foreach (var preset in presets)
        {
            options.Add(new IntSettingOption(preset, FormatEventCount(preset)));
        }

        if (!presets.Contains(currentValue))
        {
            options.Add(new IntSettingOption(currentValue, FormatEventCount(currentValue)));
            options.Sort(static (left, right) => left.Value.CompareTo(right.Value));
        }

        return options;
    }

    private static IReadOnlyList<IntSettingOption> BuildMaxMemoryOptions(int currentValue)
    {
        int[] presets = [8, 16, 32, 64, 0];
        var options = new List<IntSettingOption>(presets.Length + 1);
        var hasCurrent = false;

        foreach (var preset in presets)
        {
            options.Add(new IntSettingOption(preset, FormatMemoryBudget(preset)));
            if (preset == currentValue)
            {
                hasCurrent = true;
            }
        }

        if (!hasCurrent)
        {
            options.Insert(Math.Max(0, options.Count - 1), new IntSettingOption(currentValue, FormatMemoryBudget(currentValue)));
        }

        return options;
    }

    private static string FormatEventCount(int value)
    {
        return $"{value.ToString("N0", CultureInfo.InvariantCulture)} events";
    }

    private static IReadOnlyList<IntSettingOption> BuildConsoleMaxCountOptions(int currentValue)
    {
        int[] presets = [2_000, 10_000, 25_000, 50_000];
        var options = new List<IntSettingOption>(presets.Length + 1);
        foreach (var preset in presets)
        {
            options.Add(new IntSettingOption(preset, FormatLogCount(preset)));
        }

        if (!presets.Contains(currentValue))
        {
            options.Add(new IntSettingOption(currentValue, FormatLogCount(currentValue)));
            options.Sort(static (left, right) => left.Value.CompareTo(right.Value));
        }

        return options;
    }

    private static string FormatLogCount(int value)
    {
        return $"{value.ToString("N0", CultureInfo.InvariantCulture)} / level";
    }

    private static string FormatMemoryBudget(int megabytes)
    {
        return megabytes == 0 ? "Unlimited" : $"{megabytes.ToString(CultureInfo.InvariantCulture)} MB";
    }

    internal sealed record ExternalEditorOption(ExternalEditorKind Kind, string DisplayName);

    internal sealed record UrlTemplatePreset(string Label, string Template);

    internal sealed record IntSettingOption(int Value, string DisplayName);

    internal sealed record LogLevelOption(DevToolsLogLevel Level, string DisplayName);
}
