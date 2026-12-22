<div align="center">

<img src="https://raw.githubusercontent.com/Sylinko/OpenDevTools.Avalonia/main/img/icon-large.png" alt="OpenDevTools.Avalonia Logo" width="128" height="128" />

<h1>OpenDevTools.Avalonia</h1>

**Modern, open-source local F12 DevTools for Avalonia 12+**

<p align="center">
  <a href="https://www.nuget.org/packages/OpenDevTools.Avalonia"><img src="https://img.shields.io/nuget/v/OpenDevTools.Avalonia.svg?style=flat-square" alt="NuGet"></a>
  <a href="https://dotnet.microsoft.com/"><img src="https://img.shields.io/badge/.NET-8.0%20%7C%2010.0%20%7C%2011.0-512BD4.svg?style=flat-square" alt=".NET 8, .NET 10, and .NET 11"></a>
  <a href="https://avaloniaui.net/"><img src="https://img.shields.io/badge/Avalonia-12-blue.svg?style=flat-square" alt="Avalonia 12"></a>
  <a href="https://github.com/Sylinko/OpenDevTools.Avalonia/issues"><img src="https://img.shields.io/github/issues/Sylinko/OpenDevTools.Avalonia.svg?style=flat-square" alt="GitHub issues"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-blue.svg?style=flat-square" alt="License"></a>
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

- **Hybrid, Visual & Logical Trees**: Inspect element hierarchies seamlessly across three tree modes with fast search and live selection sync
- **Interactive Element Picker & Box Model**: Hold `Ctrl+Shift` to pick elements directly in the host window (scroll wheel cycles overlapping layers), complete with a live Box Model adorner
- **Dual-Mode Property Explorer**: Switch between **Miller Columns** and **Drill-In** views with sticky group headers, persisted resizable columns, and ReadOnly / CLR / Modified / search filters
- **Rich Inline & Flyout Property Editors**: Purpose-built editors for colors, brushes & gradients, easing curves, box shadows, thicknesses, system font families, and live cursor previews
- **Live Change Ledger & Source Navigation**: Track runtime edits with XAML and Portable PDB C# source mapping, one-click Go-to-Source (auto-detected IDE, custom command, or URL schema), and neutral AI Markdown / XAML export
- **Always-On Event Flight Recorder**: Capture routed events (`Smart` / `All` / `Off`) with host-only self-isolation, coalesced peak/span timing, a 6-lane interactive zoomable timeline, route waterfall, and a 4-tier `[DebuggerDisplay]` payload formatter
- **Popup Freeze & Controllable Animation Clock**: Freeze host popups and slow down, pause, or single-step (`16.7 ms`) animations from `0.1x` to `5x` without affecting DevTools responsiveness
- **Themes, Density & Persistent Profiles**: Light/Dark themes, `Compact` / `Comfortable` / `Large` density tiers, alternating rows, and optional profile-scoped JSON settings persistence

## ❤️ Sponsor

This project is fully open-source and free. Your support will improve this project a lot. I sincerely thank all my sponsors!

<a href="https://afdian.com/a/DearVa"><img width="200" src="https://pic1.afdiancdn.com/static/img/welcome/button-sponsorme.png" alt="爱发电"></a>
<a href="https://github.com/sponsors/Sylinko"><img width="180" src="https://github.com/Sylinko/.github/blob/main/images/github-sponsor.svg" alt="Sponsor on GitHub"></a>

## ✈️ Roadmap

- [x] Hybrid, Visual, and Logical element trees
- [x] Interactive element picker and Box Model adorner
- [x] Property explorer (Miller Columns & Drill-In) with search, filters, and sticky group headers
- [x] Rich inline & flyout property editors (Color, Brush, Easing, BoxShadows, Thickness, FontFamily, Cursor)
- [x] Styles, classes, pseudo-classes, and Value Frames inspector
- [x] Live Change Ledger with XAML/PDB source mapping, Go-to-Source, and AI Markdown / XAML export
- [x] Always-on Event Flight Recorder with 6-lane interactive timeline and route waterfall
- [x] Popup freeze and isolated controllable animation clock
- [x] Light/Dark themes, density tiers, alternating rows, and persistent settings profiles
- [ ] Trace / log console
- [ ] Performance profiler and frame graph
- [ ] 3D View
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

### 3. Configure options

Pass a `DevToolsOptions` instance to customize startup behavior, settings isolation, source navigation, and the event recorder:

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
    },
});
#endif
```

### 4. Keyboard shortcuts

All defaults can be customized via `DevToolsOptions.HotKeys` (`HotKeyConfiguration`):

| Action | Default Shortcut |
| --- | --- |
| Open / Activate DevTools | `F12` |
| Inspect Control Under Pointer | `Ctrl+Shift` |
| Toggle Popup Freeze | `Ctrl+Alt+F` |
| Toggle Animation Clock Freeze | `Ctrl+Alt+Space` |
| Freeze Value Frames | `Alt+S` |
| Resume Value Frames | `Alt+D` |
| Screenshot Selected Control | `F8` |

## ❤️ Acknowledgements

This project builds on the legacy of the **Avalonia UI** team and its contributors. We are deeply grateful for their years of effort creating and maintaining the original `Avalonia.Diagnostics`.

UI icons are adapted from [Tabler Icons](https://tabler.io/icons) (MIT License).

## 📄 License

This project is licensed under the [MIT License](LICENSE). See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) for third-party attributions.
