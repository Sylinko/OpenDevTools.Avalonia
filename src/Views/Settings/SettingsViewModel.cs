using System.Windows.Input;
using Avalonia.Input.Platform;
using Avalonia.Rendering;
using ClassicDiagnostics.Avalonia.Common;
using ClassicDiagnostics.Avalonia.Inspection.Properties;
using ClassicDiagnostics.Avalonia.Inspection.Trees;
using ClassicDiagnostics.Avalonia.Services;

namespace ClassicDiagnostics.Avalonia.Views.Settings;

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
    }
}
