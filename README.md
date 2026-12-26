<div align="center">

<img src="https://raw.githubusercontent.com/Sylinko/OpenDevTools.Avalonia/main/img/icon-large.png" alt="OpenDevTools.Avalonia Logo" width="128" height="128" />

<h1>OpenDevTools.Avalonia</h1>

**Modern, open-source local F12 DevTools for Avalonia 12+**

<p align="center">
  <a href="https://www.nuget.org/packages/OpenDevTools.Avalonia"><img src="https://img.shields.io/nuget/v/OpenDevTools.Avalonia.svg?style=flat-square" alt="NuGet"></a>
  <a href="https://dotnet.microsoft.com/"><img src="https://img.shields.io/badge/.NET-8.0%20%7C%2010.0%20%7C%2011.0-512BD4.svg?style=flat-square" alt=".NET 8, .NET 10, and .NET 11"></a>
  <a href="https://avaloniaui.net/"><img src="https://img.shields.io/badge/Avalonia-12-blue.svg?style=flat-square" alt="Avalonia 12"></a>
  <a href="https://github.com/Sylinko/OpenDevTools.Avalonia/issues"><img src="https://img.shields.io/github/issues/Sylinko/OpenDevTools.Avalonia.svg?style=flat-square" alt="GitHub issues"></a>
  <a href="https://github.com/Sylinko/OpenDevTools.Avalonia/blob/main/LICENSE"><img src="https://img.shields.io/badge/License-MIT-blue.svg?style=flat-square" alt="License"></a>
</p>

<br/>

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="https://raw.githubusercontent.com/Sylinko/OpenDevTools.Avalonia/main/img/banner-dark.png" />
  <source media="(prefers-color-scheme: light)" srcset="https://raw.githubusercontent.com/Sylinko/OpenDevTools.Avalonia/main/img/banner-light.png" />
  <img src="https://raw.githubusercontent.com/Sylinko/OpenDevTools.Avalonia/main/img/banner-dark.png" alt="OpenDevTools.Avalonia Screenshot" width="840" />
</picture>

</div>

<br/>

## 👋 Introduction

With the release of Avalonia 12, the open-source F12 DevTools ([Avalonia.Diagnostics](https://github.com/AvaloniaUI/Avalonia.Diagnostics)) was retired in favor of the commercial [Avalonia Accelerate](https://avaloniaui.net/Accelerate) suite.

While Accelerate represents the official flagship tooling, many developers and open-source projects benefit from fast, lightweight, offline local DevTools. **`OpenDevTools.Avalonia`** began as a community port of Avalonia 11's `Avalonia.Diagnostics` and has since been rebuilt from the ground up into a modern, zero-external-UI-dependency local DevTools for **Avalonia 12+**.

## ⭐ Features

- **Element Inspector & Live Picker**
  - Inspect hierarchies seamlessly across **Hybrid**, **Visual**, and **Logical** trees with fast search and live selection sync
  - Interactive **Pick Mode** with a live **Box Model** adorner (scroll wheel cycles overlapping layers, hold `Alt` to include `IsHitTestVisible=false` visuals, `Esc`/right-click cancels), plus a quick `Ctrl+Shift` shortcut to inspect the control under the pointer
  - Inspect applied styles, classes, pseudo-classes, and Value Frames with style `Go to Source` and cross-tab `Reveal in Resources`
  - Inspect and live-edit scoped **Resources** (`Local` / `Ancestors` / `App`) with effective `ThemeVariant` resolution, shadowing indicators, one-click `Override locally`, and reversible resource dictionary change tracking/export
- **Property Explorer & Rich Editors**
  - Switch between **Miller Columns** and **Drill-In** views with sticky group headers, persisted resizable columns, and ReadOnly / CLR / Modified / search filters
  - Inspect and edit collections, dictionaries, and multidimensional arrays with inline add/remove and drag-to-reorder
  - Inspect **Value Source Provenance** (`DynamicResource`, `Binding`, `TemplateBinding`, `MultiBinding`, precedence stack, inheritance chain, binding error diagnostics) and live-edit expressions in place
  - Built-in inline & flyout editors for colors, brushes & gradients, easing curves, box shadows, thicknesses, system font families, and live cursor previews, automatically pausing live refresh on the row being edited
- **Live Change Ledger & Source Navigation**
  - Track runtime literal and expression edits with XAML and Portable PDB C# source mapping, and honestly restore or replay original expressions on undo
  - One-click **Go-to-Source** via auto-detected IDE, custom command, or URL schema, plus neutral AI Markdown / XAML export (including live markup extensions and `MultiBinding` property elements)
- **Always-On Event Flight Recorder**
  - Toggleable host-only routed event capture with consecutive high-frequency coalescing (`GroupDuplicates`) and pre-subscription multi-line glob `CaptureFilter` (with context-menu `Ignore at Source`)
  - 6-lane interactive zoomable timeline, route waterfall, sticky auto-scroll, and a 4-tier `[DebuggerDisplay]` payload formatter
- **Structured Log Console**
  - Built-in sources for **Avalonia Logger** (live minimum level), `System.Diagnostics.Trace`, passive `TaskScheduler.UnobservedTaskException`, and opt-in `Console.Out` / `Console.Error` tee, plus pluggable `IDevToolsLogCollector` / `IDevToolsLogSource` extensibility
  - Per-level ring buffers (high-frequency `Verbose` floods never evict `Error` / `Fatal`), consecutive duplicate coalescing, and DevTools self-log isolation
  - Multi-expand inline detail cards (full message, searchable properties, exception stack traces, element `Locate`) on a custom variable-height virtualizing panel with stable scroll anchoring, stable zebra parity, and sticky auto-scroll
  - Context-preserving `Ctrl+F` find, structured query & dismissible filter chips, multi-line glob `CaptureFilter`, and Markdown / JSON export
- **Runtime Controls & Workspace UX**
  - Freeze host popups and slow down, pause, or single-step (`16.7 ms`) animations from `0.1x` to `5x` without affecting DevTools responsiveness
  - Hold `Ctrl` (Task Manager–style) to pause live refresh across lists and property views
  - Light/Dark themes, `Compact` / `Comfortable` / `Large` density tiers, alternating rows, and optional profile-scoped JSON settings persistence

## 📸 Screenshots

<table>
  <tr>
    <td width="50%" align="center">
      <picture>
        <source media="(prefers-color-scheme: dark)" srcset="https://github.com/user-attachments/assets/d35c4374-4c16-4df0-ac32-3b9ad83efd16" />
        <source media="(prefers-color-scheme: light)" srcset="https://github.com/user-attachments/assets/be947aaf-7550-4757-be21-1389c29f5959" />
        <img src="https://github.com/user-attachments/assets/d35c4374-4c16-4df0-ac32-3b9ad83efd16" alt="Value Source and Live Expression Editor" />
      </picture>
      <br/><sub><b>Value Source &amp; Live Expression Editor</b><br/>Provenance, precedence stack, and inline expression editing</sub>
    </td>
    <td width="50%" align="center">
      <picture>
        <source media="(prefers-color-scheme: dark)" srcset="https://github.com/user-attachments/assets/9e48e47f-6d7b-464c-8895-bead63dd034d" />
        <source media="(prefers-color-scheme: light)" srcset="https://github.com/user-attachments/assets/694d862f-6654-4f3e-93df-0bc620409575" />
        <img src="https://github.com/user-attachments/assets/9e48e47f-6d7b-464c-8895-bead63dd034d" alt="Rich Live Editors" />
      </picture>
      <br/><sub><b>Rich Live Editors</b><br/>Brush &amp; color, easing curve, box shadow, box model, and system fonts</sub>
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <picture>
        <source media="(prefers-color-scheme: dark)" srcset="https://github.com/user-attachments/assets/533db520-67cc-432b-91e1-67a445627af7" />
        <source media="(prefers-color-scheme: light)" srcset="https://github.com/user-attachments/assets/317b461f-18ee-4009-a8eb-f58f6dbd62dd" />
        <img src="https://github.com/user-attachments/assets/533db520-67cc-432b-91e1-67a445627af7" alt="Scoped Resources Inspector" />
      </picture>
      <br/><sub><b>Scoped Resources Inspector</b><br/>Local, ancestor, and app resource groups with live editing</sub>
    </td>
    <td width="50%" align="center">
      <picture>
        <source media="(prefers-color-scheme: dark)" srcset="https://github.com/user-attachments/assets/fb71220b-5b5d-4c3e-b134-4d7681264ae4" />
        <source media="(prefers-color-scheme: light)" srcset="https://github.com/user-attachments/assets/a7f83cd1-07ab-4f07-bd09-7217f519566d" />
        <img src="https://github.com/user-attachments/assets/fb71220b-5b5d-4c3e-b134-4d7681264ae4" alt="Live Change Ledger" />
      </picture>
      <br/><sub><b>Live Change Ledger</b><br/>Reversible runtime edits with AI Markdown and XAML export</sub>
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <picture>
        <source media="(prefers-color-scheme: dark)" srcset="https://github.com/user-attachments/assets/1b5e1264-ce90-42f7-bf8f-a7ce5ccaccd3" />
        <source media="(prefers-color-scheme: light)" srcset="https://github.com/user-attachments/assets/b9964139-e83d-49d1-97d3-9e06be3fb324" />
        <img src="https://github.com/user-attachments/assets/1b5e1264-ce90-42f7-bf8f-a7ce5ccaccd3" alt="Event Flight Recorder" />
      </picture>
      <br/><sub><b>Event Flight Recorder</b><br/>6-lane interactive timeline, coalesced stream, and route waterfall</sub>
    </td>
    <td width="50%" align="center">
      <picture>
        <source media="(prefers-color-scheme: dark)" srcset="https://github.com/user-attachments/assets/4e8b3a1c-f9eb-4388-9bf4-d7e725b86e52" />
        <source media="(prefers-color-scheme: light)" srcset="https://github.com/user-attachments/assets/a1087ced-87e5-477d-9416-de78becd5858" />
        <img src="https://github.com/user-attachments/assets/4e8b3a1c-f9eb-4388-9bf4-d7e725b86e52" alt="Structured Log Console" />
      </picture>
      <br/><sub><b>Structured Log Console</b><br/>Multi-expand recessed drawers, property search, and clickable stack traces</sub>
    </td>
  </tr>
</table>

## ❤️ Sponsor

This project is fully open-source and free. Your support will improve this project a lot. I sincerely thank all my sponsors!

<a href="https://afdian.com/a/DearVa"><img src="https://img.shields.io/badge/Sponsor-Afdian-946CE6?style=flat-square" alt="Sponsor on Afdian"></a>
<a href="https://github.com/sponsors/Sylinko"><img width="180" src="https://raw.githubusercontent.com/Sylinko/.github/main/images/github-sponsor.svg" alt="Sponsor on GitHub"></a>

## ✈️ Roadmap

- **Elements & Inspection**
  - [x] Hybrid, Visual, and Logical element trees
  - [x] Interactive element picker and Box Model adorner
  - [x] Styles, classes, pseudo-classes, and Value Frames inspector with `Go to Source`
  - [x] Scoped `Resources` inspector with live in-place editing, `Override locally`, and reversible dictionary tracking (`Local` / `Ancestors` / `App`, `ThemeVariant`, shadowing)
  - [ ] 3D View
- **Properties & Live Editing**
  - [x] Dual-mode property explorer (Miller Columns & Drill-In) with search, filters, and collection editing
  - [x] Value Source Provenance popover & live expression editor (`DynamicResource`, `Binding`, `TemplateBinding`, `MultiBinding`)
  - [x] Rich inline & flyout property editors (Color, Brush, Easing, BoxShadows, Thickness, FontFamily, Cursor)
  - [x] Expression-aware Live Change Ledger with XAML/PDB source mapping, Go-to-Source, and AI Markdown / XAML export
- **Events & Diagnostics**
  - [x] Always-on Event Flight Recorder with 6-lane interactive timeline, route waterfall, and glob `CaptureFilter`
  - [x] Popup freeze and isolated controllable animation clock
  - [ ] Performance profiler and frame graph
- **Console & Logging**
  - [x] Structured log console (Avalonia Logger, Trace, StdOut/Err, UnobservedTaskException & pluggable `IDevToolsLogSource`)
  - [ ] Interactive C# REPL / expression evaluator with completion
  - [ ] Companion logging adapters (Serilog, NLog, OpenTelemetry, `Microsoft.Extensions.Logging`)
  - [ ] Dockable bottom Console drawer
- **Workspace & Integrations**
  - [x] Light/Dark themes, density tiers, alternating rows, hold-`Ctrl` refresh pause, and persistent settings profiles
  - [ ] Search history and autocomplete
  - [ ] MCP server / AI agent integration

## 🚀 Getting Started

### 1. Install the NuGet package

Install the package via the .NET CLI:

```bash
dotnet add package OpenDevTools.Avalonia
```

or use the NuGet Package Manager in your IDE.

### 2. Attach OpenDevTools

Call `this.AttachDevTools()` on your `Application` inside `OnFrameworkInitializationCompleted()`:

```csharp
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using OpenDevTools.Avalonia;

public partial class App : Application
{
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow();
        }

        base.OnFrameworkInitializationCompleted();

#if DEBUG
        this.AttachDevTools();
#endif
    }
}
```

> **Trimming & NativeAOT:** `OpenDevTools.Avalonia` relies on reflection and internal Avalonia APIs for live inspection. Always guard `AttachDevTools()` with `#if DEBUG` (and optionally condition the `PackageReference` on `Debug`) when publishing trimmed or NativeAOT applications.

### 3. Configure options

Pass a `DevToolsOptions` instance to customize startup behavior, settings isolation, source navigation, the event recorder, the log console, and AI exports:

```csharp
using Avalonia.Input;
using Avalonia.Styling;
using OpenDevTools.Avalonia;

#if DEBUG
this.AttachDevTools(new DevToolsOptions
{
    Gesture = new KeyGesture(Key.F12),
    ThemeVariant = ThemeVariant.Dark,
    SettingsProfile = "MyApp",
    OpenSourceHandler = (filePath, line, column) =>
    {
        // Return true if your host handled opening the file.
        return false;
    },
    EventRecorder = new EventRecorderOptions
    {
        Enabled = true,
        GroupDuplicates = true,
        MaxEventCount = 10_000,
        MaxMemoryMegabytes = 16,
        CaptureFilter = "-InputElement.PointerMoved\n-InputElement.PointerWheelChanged",
    },
    Console = new ConsoleOptions
    {
        MaxLogCount = 10_000,
        AvaloniaLoggerMinLevel = DevToolsLogLevel.Warning,
        CaptureStandardOutput = false,
        GroupConsecutiveDuplicates = true,
        CaptureFilter = "-Avalonia/Visual",
    },
    AiExport = new AiExportOptions
    {
        DefaultPreset = AiExportPreset.Standard,
        RedactionMode = AiRedactionMode.Secrets,
        IncludeSourceContext = false,
        ExtraSensitiveKeys = { "ApiKey", "SessionToken" },
    },
});
#endif
```

### 4. Custom log sources & direct logging

Write structured logs directly from anywhere in your app, plug in custom `IDevToolsLogSource` implementations (for example, Serilog, NLog, OpenTelemetry, or `ILogger`), or open a specific view programmatically:

```csharp
using Avalonia;
using OpenDevTools.Avalonia;

// Emit a structured log entry linked to a control (safe from any thread).
Application.Current?.GetDevToolsLogCollector()?.Log(
    DevToolsLogLevel.Information,
    "Loaded document",
    source: "App",
    category: "Editor",
    properties: [new KeyValuePair<string, object?>("LineCount", 128)],
    visualSource: this);

// Register a custom IDevToolsLogSource dynamically (or add to options.Console.Sources).
using var sourceHandle = Application.Current?.GetDevToolsLogCollector()?.RegisterSource(myCustomLogSource);

// Open or activate DevTools directly on the Console tab.
Application.Current?.OpenDevTools(DevToolsViewKind.Console);
```

### 5. Keyboard shortcuts

All global defaults can be customized via `DevToolsOptions.HotKeys` (`HotKeyConfiguration`):

| Action | Default Shortcut |
| --- | --- |
| Open / Activate DevTools | `F12` |
| Inspect Control Under Pointer | `Ctrl+Shift` |
| Toggle Popup Freeze | `Ctrl+Alt+F` |
| Toggle Animation Clock Freeze | `Ctrl+Alt+Space` |
| Freeze Value Frames | `Alt+S` |
| Resume Value Frames | `Alt+D` |
| Screenshot Selected Control | `F8` |

In-window shortcuts & interactions:

| Action | Shortcut |
| --- | --- |
| Include Hit-Test-Off Visuals (Pick Mode) | Hold `Alt` |
| Pause Live Refresh (Task Manager–style) | Hold `Ctrl` |
| Search / Filter / Find (Elements, Styles, Resources, Changes, Events, Console) | `Ctrl+F` |
| Clear Logs (Console) | `Ctrl+L` |
| Solo Level Filter (Console) | `Alt+Click` level pill |
| Close Find Bar / Clear Timeline Selection or Zoom | `Esc` |

## ❤️ Acknowledgements

This project builds on the legacy of the **Avalonia UI** team and its contributors. We are deeply grateful for their years of effort creating and maintaining the original `Avalonia.Diagnostics`.

UI icons are adapted from [Tabler Icons](https://tabler.io/icons) (MIT License).

## 📄 License

This project is licensed under the [MIT License](https://github.com/Sylinko/OpenDevTools.Avalonia/blob/main/LICENSE). See [THIRD-PARTY-NOTICES.md](https://github.com/Sylinko/OpenDevTools.Avalonia/blob/main/THIRD-PARTY-NOTICES.md) for third-party attributions.
