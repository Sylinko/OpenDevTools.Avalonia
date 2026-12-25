using System.Text.Json.Serialization;
using OpenDevTools.Avalonia.Inspection.Properties;
using OpenDevTools.Avalonia.Inspection.Trees;

namespace OpenDevTools.Avalonia.Services;

internal sealed class DevToolsSettingsData
{
    public int SchemaVersion { get; set; } = 1;

    public DevToolsThemePreference? Theme { get; set; }

    public DevToolsDensity? Density { get; set; }

    public bool? AlternatingPropertyRows { get; set; }

    public bool? ShowImplementedInterfaces { get; set; }

    public ElementsTreeMode? PreferredTreeMode { get; set; }

    public PropertiesExplorerMode? PreferredPropertiesMode { get; set; }

    public double? PropertyNameColumnWidth { get; set; }

    public double? PropertyValueColumnWidth { get; set; }

    public ExternalEditorKind? ExternalEditor { get; set; }

    public string? CustomEditorCommand { get; set; }

    public string? CustomEditorArguments { get; set; }

    public string? CustomEditorUrlTemplate { get; set; }

    public bool? EventRecorderEnabled { get; set; }

    public int? EventRecorderMaxCount { get; set; }

    public int? EventRecorderMaxMemoryMegabytes { get; set; }

    public bool? EventRecorderGroupDuplicates { get; set; }

    public string? EventRecorderCaptureFilter { get; set; }

    public TimelineWheelMode? TimelineWheelMode { get; set; }

    public double? EventTimeColumnWidth { get; set; }

    public double? EventNameColumnWidth { get; set; }

    public double? EventSourceColumnWidth { get; set; }

    public double? EventHandledByColumnWidth { get; set; }

    public double? EventDurationColumnWidth { get; set; }

    public int? ConsoleMaxLogCount { get; set; }

    public bool? ConsoleCaptureAvaloniaLogger { get; set; }

    public DevToolsLogLevel? ConsoleAvaloniaLoggerMinLevel { get; set; }

    public bool? ConsoleCaptureSystemTrace { get; set; }

    public bool? ConsoleCaptureStandardOutput { get; set; }

    public bool? ConsoleCaptureUnobservedTaskExceptions { get; set; }

    public bool? ConsoleGroupDuplicates { get; set; }

    public string? ConsoleCaptureFilter { get; set; }

    public AiExportPreset? AiExportPreset { get; set; }

    public AiRedactionMode? AiExportRedactionMode { get; set; }

    public bool? AiExportIncludeSourceContext { get; set; }

    public bool? IsAccelerateBannerDismissed { get; set; }

    public double? WindowWidth { get; set; }

    public double? WindowHeight { get; set; }

    public bool? WindowMaximized { get; set; }

    public double? ElementsTreePaneRatio { get; set; }

    public double? ChangesPreviewPaneWidth { get; set; }

    public double? EventsWaterfallPaneWidth { get; set; }

    public double? ElementEventsWaterfallHeight { get; set; }
}

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(DevToolsSettingsData))]
internal sealed partial class DevToolsSettingsJsonContext : JsonSerializerContext;
