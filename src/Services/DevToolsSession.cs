using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input.Raw;
using ClassicDiagnostics.Avalonia.Common;
using ClassicDiagnostics.Avalonia.Inspection.Properties;
using ClassicDiagnostics.Avalonia.Internals;
using ClassicDiagnostics.Avalonia.Services.Changes;
using ClassicDiagnostics.Avalonia.Services.Events;
using ClassicDiagnostics.Avalonia.Services.SourceMapping;
using ClassicDiagnostics.Avalonia.Views;

namespace ClassicDiagnostics.Avalonia.Services;

internal sealed class DevToolsSession : IDisposable
{
    private readonly CompositeDisposable _disposables = new();
    private DevToolsWindow? _window;
    private bool _isDisposed;

    public DevToolsSession(Application application, DevToolsOptions options)
    {
        Application = application ?? throw new ArgumentNullException(nameof(application));
        Options = options ?? throw new ArgumentNullException(nameof(options));

        var realGlobalClock = AvaloniaInternals.GetGlobalClock()
            ?? throw new InvalidOperationException("IGlobalClock is not registered on AvaloniaLocator. AttachDevTools must be called after framework initialization.");

        ClockService = new ControllableClockService(realGlobalClock, registerAsGlobal: true);
        Settings = new DevToolsSettingsService(Options);
        RootRegistry = new DevToolsRootRegistry(Application);
        EventRecorder = new EventFlightRecorderService(Settings, Options.EventRecorder, RootRegistry);
        PopupFreezeService = new PopupFreezeService(RootRegistry);
        SourceLocator = new CompositeSourceLocator([new XamlSourceInfoLocator(), new PdbTypeSourceLocator()]);
        ChangeLedger = new DevToolsChangeLedger(SourceLocator);
        XamlValueSerializer = new DefaultXamlValueSerializer();
        SourceSnippetReader = new SourceSnippetReader();
        ChangeExportService = new ChangeExportService(XamlValueSerializer, SourceSnippetReader);
        SourceNavigationService = new SourceNavigationService(Options, Settings);
        PickerService = new ElementPickerService(RootRegistry, ClockService, PopupFreezeService, SourceLocator, Options.HotKeys);

        _disposables.Add(PickerService);
        _disposables.Add(PopupFreezeService);
        _disposables.Add(EventRecorder);
        _disposables.Add(RootRegistry);
        _disposables.Add(Settings);
        _disposables.Add(ClockService);

        if (AvaloniaInternals.GetInputManager() is { } inputManager)
        {
            _disposables.Add(inputManager.PreProcess.Subscribe(OnInputPreProcess));
        }

        if (Application.ApplicationLifetime is IControlledApplicationLifetime controlled)
        {
            controlled.Exit += OnApplicationExit;
            _disposables.Add(new ActionDisposable(() => controlled.Exit -= OnApplicationExit));
        }

        PickerService.ScreenshotRequested += OnScreenshotRequested;
        _disposables.Add(new ActionDisposable(() => PickerService.ScreenshotRequested -= OnScreenshotRequested));
    }

    public Application Application { get; }

    public DevToolsOptions Options { get; }

    public ControllableClockService ClockService { get; }

    public DevToolsSettingsService Settings { get; }

    public DevToolsRootRegistry RootRegistry { get; }

    public EventFlightRecorderService EventRecorder { get; }

    public PopupFreezeService PopupFreezeService { get; }

    public ISourceLocator SourceLocator { get; }

    public ISourceNavigationService SourceNavigationService { get; }

    public DevToolsChangeLedger ChangeLedger { get; }

    public IXamlValueSerializer XamlValueSerializer { get; }

    public SourceSnippetReader SourceSnippetReader { get; }

    public ChangeExportService ChangeExportService { get; }

    public IPropertyMutationRecorder MutationRecorder => ChangeLedger;

    public PropertyEditorRegistry EditorRegistry { get; } = PropertyEditorRegistry.CreateDefault();

    public HashSet<PropertyEntryKey> PinnedPropertyKeys { get; } = [];

    public ElementPickerService PickerService { get; }

    public void ShowOrActivate()
    {
        if (_isDisposed)
        {
            return;
        }

        if (_window is { } existingWindow)
        {
            EventRecorder.SetDevToolsWindowOpen(true);
            PickerService.IsHotKeysActive = true;
            existingWindow.Activate();
            PickerService.SelectInitialFocusIfEmpty();
            return;
        }

        var window = new DevToolsWindow(this)
        {
            Width = Options.Size.Width,
            Height = Options.Size.Height,
        };

        window.Closed += OnWindowClosed;
        _window = window;

        EventRecorder.SetDevToolsWindowOpen(true);
        PickerService.IsHotKeysActive = true;
        PickerService.SelectInitialFocusIfEmpty();
        window.Show();
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        EventRecorder.SetDevToolsWindowOpen(false);
        PickerService.IsHotKeysActive = false;
        PickerService.IsPicking = false;

        if (_window is { } window)
        {
            window.Closed -= OnWindowClosed;
            _window = null;
            window.Close();
        }

        _disposables.Dispose();
    }

    private void OnInputPreProcess(RawInputEventArgs e)
    {
        if (_isDisposed || e is not RawKeyEventArgs { Type: RawKeyEventType.KeyUp } keyArgs)
        {
            return;
        }

        if (AvaloniaInternals.MatchesKeyGesture(Options.Gesture, keyArgs.Key, keyArgs.Modifiers))
        {
            ShowOrActivate();
            e.Handled = true;
        }
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        if (sender is DevToolsWindow window)
        {
            window.Closed -= OnWindowClosed;
            if (ReferenceEquals(_window, window))
            {
                _window = null;
                EventRecorder.SetDevToolsWindowOpen(false);
                PickerService.IsHotKeysActive = false;
                PickerService.IsPicking = false;
            }
        }
    }

    private void OnApplicationExit(object? sender, ControlledApplicationLifetimeExitEventArgs e)
    {
        Dispose();
    }

    private void OnScreenshotRequested()
    {
        if (PickerService.SelectedVisual is Control control)
        {
            Options.ScreenshotHandler.Take(control).Detach("Failed to capture control screenshot.");
        }
    }
}