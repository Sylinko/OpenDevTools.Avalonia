using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input.Raw;
using OpenDevTools.Avalonia.Controls.DetachableInspector;
using OpenDevTools.Avalonia.Inspection.Properties;
using OpenDevTools.Avalonia.Internals;
using OpenDevTools.Avalonia.Services.AiExport;
using OpenDevTools.Avalonia.Services.Changes;
using OpenDevTools.Avalonia.Services.Console;
using OpenDevTools.Avalonia.Services.Events;
using OpenDevTools.Avalonia.Services.SourceMapping;
using OpenDevTools.Avalonia.Views;
using OpenDevTools.Avalonia.Views.Elements.Properties.Editors;

namespace OpenDevTools.Avalonia.Services;

internal sealed class DevToolsSession : IDisposable
{
    private readonly CompositeDisposable _disposables = new();
    private readonly Action<DevToolsSession>? _onDisposed;
    private DevToolsWindow? _window;
    private bool _isDisposed;

    public DevToolsSession(Application application, DevToolsOptions options, Action<DevToolsSession>? onDisposed = null)
    {
        Application = application ?? throw new ArgumentNullException(nameof(application));
        Options = options ?? throw new ArgumentNullException(nameof(options));
        _onDisposed = onDisposed;

        var realGlobalClock = AvaloniaInternals.GetGlobalClock()
            ?? throw new InvalidOperationException("IGlobalClock is not registered on AvaloniaLocator. AttachDevTools must be called after framework initialization.");

        try
        {
            ClockService = new ControllableClockService(realGlobalClock, registerAsGlobal: true);
            _disposables.Add(ClockService);

            Settings = new DevToolsSettingsService(Options);
            _disposables.Add(Settings);

            // Register before ConsoleLogCollectorService so existing DevTools visuals are tagged
            // in ObjectOwnershipCache BEFORE AvaloniaLoggerLogSource lowers its min level to Verbose.
            Settings.PropertyChanged += OnSettingsPropertyChangedForLogGuard;
            _disposables.Add(Disposable.Create(() => Settings.PropertyChanged -= OnSettingsPropertyChangedForLogGuard));

            var eventRecorderOptions = Options.EventRecorder ?? new EventRecorderOptions();
            var consoleOptions = Options.Console ?? new ConsoleOptions();
            var hotKeys = Options.HotKeys ?? new HotKeyConfiguration();

            RootRegistry = new DevToolsRootRegistry(Application);
            _disposables.Add(RootRegistry);

            EventRecorder = new EventFlightRecorderService(Settings, eventRecorderOptions, RootRegistry);
            _disposables.Add(EventRecorder);

            LogCollector = new ConsoleLogCollectorService(Settings, consoleOptions);
            _disposables.Add(LogCollector);

            PopupFreezeService = new PopupFreezeService(RootRegistry);
            _disposables.Add(PopupFreezeService);

            ToastService = new DevToolsToastService();
            _disposables.Add(ToastService);

            SourceLocator = new CompositeSourceLocator([new XamlSourceInfoLocator(), new PdbTypeSourceLocator()]);
            ChangeLedger = new DevToolsChangeLedger(SourceLocator);
            XamlValueSerializer = new DefaultXamlValueSerializer();
            SourceSnippetReader = new SourceSnippetReader();
            ChangeExportService = new ChangeExportService(XamlValueSerializer, SourceSnippetReader);
            SourceNavigationService = new SourceNavigationService(
                Options,
                Settings,
                onOpenFailed: message => ToastService.Show(message, DevToolsToastSeverity.Warning));
            AiExportService = new AiExportService(this);
            DetachedInspectors = new DetachableInspectorManager();
            _disposables.Add(DetachedInspectors);

            PickerService = new ElementPickerService(RootRegistry, ClockService, PopupFreezeService, SourceLocator, hotKeys);
            _disposables.Add(PickerService);

            if (AvaloniaInternals.GetInputManager() is { } inputManager)
            {
                _disposables.Add(inputManager.PreProcess.Subscribe(OnInputPreProcess));
            }

            if (Application.ApplicationLifetime is IControlledApplicationLifetime controlled)
            {
                controlled.Exit += OnApplicationExit;
                _disposables.Add(Disposable.Create(() => controlled.Exit -= OnApplicationExit));
            }

            PickerService.ScreenshotRequested += OnScreenshotRequested;
            _disposables.Add(Disposable.Create(() => PickerService.ScreenshotRequested -= OnScreenshotRequested));
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public Application Application { get; }

    public DevToolsOptions Options { get; }

    public ControllableClockService ClockService { get; }

    public DevToolsSettingsService Settings { get; }

    public DevToolsRootRegistry RootRegistry { get; }

    public EventFlightRecorderService EventRecorder { get; }

    public ConsoleLogCollectorService LogCollector { get; }

    public PopupFreezeService PopupFreezeService { get; }

    public LiveRefreshHoldService RefreshHold { get; } = new();

    public DevToolsToastService ToastService { get; }

    public ISourceLocator SourceLocator { get; }

    public ISourceNavigationService SourceNavigationService { get; }

    public DevToolsChangeLedger ChangeLedger { get; }

    public IXamlValueSerializer XamlValueSerializer { get; }

    public SourceSnippetReader SourceSnippetReader { get; }

    public ChangeExportService ChangeExportService { get; }

    public AiExportService AiExportService { get; }

    public DetachableInspectorManager DetachedInspectors { get; }

    public IPropertyMutationRecorder MutationRecorder => ChangeLedger;

    public PropertyEditorRegistry EditorRegistry { get; } = DefaultPropertyEditorRegistry.Create();

    public HashSet<PropertyEntryKey> PinnedPropertyKeys { get; } = [];

    public ElementPickerService PickerService { get; }

    internal DevToolsWindow? ActiveWindow => _window;

    public bool ShowOrActivate(DevToolsViewKind? initialView = null)
    {
        if (_isDisposed)
        {
            return false;
        }

        RootRegistry.RefreshHostTopLevels();

        if (_window is { } existingWindow)
        {
            if (initialView is { } view && Enum.IsDefined(view))
            {
                existingWindow.ViewModel.SelectView(view);
            }

            EventRecorder.SetDevToolsWindowOpen(true);
            LogCollector.SetDevToolsWindowOpen(true);
            PickerService.IsHotKeysActive = true;
            PickerService.RefreshFocusedElement();
            if (existingWindow.WindowState == WindowState.Minimized)
            {
                existingWindow.WindowState = WindowState.Normal;
            }

            existingWindow.Activate();
            PickerService.SelectInitialFocusIfEmpty();
            return true;
        }

        var window = new DevToolsWindow(this)
        {
            Width = Settings.WindowWidth,
            Height = Settings.WindowHeight,
        };

        window.Closed += OnWindowClosed;
        _window = window;

        try
        {
            if (initialView is { } launchView && Enum.IsDefined(launchView))
            {
                window.ViewModel.SelectView(launchView);
            }

            EventRecorder.SetDevToolsWindowOpen(true);
            LogCollector.SetDevToolsWindowOpen(true);
            PickerService.IsHotKeysActive = true;
            PickerService.RefreshFocusedElement();
            PickerService.SelectInitialFocusIfEmpty();
            window.Show();
            return true;
        }
        catch
        {
            window.Closed -= OnWindowClosed;
            if (ReferenceEquals(_window, window))
            {
                _window = null;
            }

            EventRecorder.SetDevToolsWindowOpen(false);
            LogCollector.SetDevToolsWindowOpen(false);
            PickerService.ResetOnWindowClosed();
            window.ViewModel.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        RefreshHold.SetHeld(false);
        // ReSharper disable once ConditionalAccessQualifierIsNonNullableAccordingToAPIContract
        DetachedInspectors?.CloseAll();
        // ReSharper disable once ConditionalAccessQualifierIsNonNullableAccordingToAPIContract
        EventRecorder?.SetDevToolsWindowOpen(false);
        // ReSharper disable once ConditionalAccessQualifierIsNonNullableAccordingToAPIContract
        LogCollector?.SetDevToolsWindowOpen(false);
        // ReSharper disable once ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract
        if (PickerService is not null)
        {
            PickerService.ResetOnWindowClosed();
        }

        if (_window is { } window)
        {
            window.Closed -= OnWindowClosed;
            _window = null;
            window.Close();
        }

        _disposables.Dispose();
        _onDisposed?.Invoke(this);
    }

    private void OnInputPreProcess(RawInputEventArgs e)
    {
        if (_isDisposed || e.Handled || e is not RawKeyEventArgs { Type: RawKeyEventType.KeyUp } keyArgs)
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
                RefreshHold.SetHeld(false);
                DetachedInspectors.CloseAll();
                ToastService.Clear();
                PopupFreezeService.IsFrozen = false;
                ClockService.Reset();
                EventRecorder.SetDevToolsWindowOpen(false);
                LogCollector.SetDevToolsWindowOpen(false);
                PickerService.ResetOnWindowClosed();
            }
        }
    }

    private void OnApplicationExit(object? sender, ControlledApplicationLifetimeExitEventArgs e)
    {
        Dispose();
    }

    private void OnSettingsPropertyChangedForLogGuard(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DevToolsSettingsService.ConsoleAvaloniaLoggerMinLevel)
                or nameof(DevToolsSettingsService.ConsoleCaptureAvaloniaLogger) &&
            _window is { } window)
        {
            AvaloniaInternals.MarkDevToolsSubtree(window);
        }
    }

    private void OnScreenshotRequested()
    {
        if (PickerService.SelectedVisual is Control control && Options.ScreenshotHandler is { } screenshotHandler)
        {
            screenshotHandler.Take(control).Detach("Failed to capture control screenshot.");
        }
    }
}