using System.Collections.ObjectModel;
using System.Reflection;
using Avalonia.Controls.Metadata;
using Avalonia.Input.Platform;
using OpenDevTools.Avalonia.Inspection.Properties;
using OpenDevTools.Avalonia.Internals;
using OpenDevTools.Avalonia.Services;
using OpenDevTools.Avalonia.Services.SourceMapping;

namespace OpenDevTools.Avalonia.Inspection.Styles;

internal sealed record StylesFilterState(
    FilterMatcherState Filter,
    bool ShowInactiveFrames = false)
{
    public static StylesFilterState Default { get; } = new(FilterMatcherState.Default);
}

internal sealed class ElementStylesViewModel : ObservableObject, IDisposable
{
    private readonly AvaloniaObject _target;
    private readonly StyledElement? _styledElement;
    private readonly IPropertyMutationRecorder _mutationRecorder;
    private readonly ISourceLocator _sourceLocator;
    private readonly ISourceNavigationService? _sourceNavigator;
    private readonly Action<object, object>? _revealResource;
    private readonly Func<IClipboard?>? _clipboardProvider;
    private readonly LiveRefreshScheduler _frameRefreshScheduler;
    private readonly LiveRefreshScheduler _classesRefreshScheduler;
    private readonly CompositeDisposable _subscriptions = new();
    private string? _classEditError;
    private string? _pseudoClassEditError;
    private bool _isDisposed;

    public ElementStylesViewModel(
        AvaloniaObject target,
        ISourceLocator sourceLocator,
        Func<IClipboard?>? clipboardProvider,
        Action<AvaloniaProperty> navigateToProperty,
        IPropertyMutationRecorder? mutationRecorder = null,
        ISourceNavigationService? sourceNavigator = null,
        StylesFilterState? initialFilterState = null,
        LiveRefreshHoldService? refreshHold = null,
        Action<object, object>? revealResource = null)
    {
        _target = target ?? throw new ArgumentNullException(nameof(target));
        _styledElement = target as StyledElement;
        _sourceLocator = sourceLocator;
        _clipboardProvider = clipboardProvider;
        _mutationRecorder = mutationRecorder ?? NullPropertyMutationRecorder.Instance;
        _sourceNavigator = sourceNavigator;
        _revealResource = revealResource;

        _frameRefreshScheduler = new LiveRefreshScheduler(
            RefreshFramesState,
            refreshHold,
            postToDispatcher: true,
            priority: DispatcherPriority.Background,
            canRefresh: () => !_isDisposed && !FreezeFrames);
        _classesRefreshScheduler = new LiveRefreshScheduler(
            () =>
            {
                RefreshClasses();
                SyncPseudoClasses();
            },
            refreshHold,
            canRefresh: () => !_isDisposed);
        _subscriptions.Add(_frameRefreshScheduler);
        _subscriptions.Add(_classesRefreshScheduler);

        var typeName = target.GetType().Name;
        var elementName = _styledElement?.Name;
        ElementHeader = string.IsNullOrEmpty(elementName) ? typeName : $"{typeName}#{elementName}";

        var source = sourceLocator.Locate(target);
        SourceLocation = source;
        SourceText = source?.DisplayText;
        CanOpenSource = source is not null && sourceNavigator?.CanOpen(source) is true;
        SourceActionToolTip = source is not null
            ? (CanOpenSource && sourceNavigator is not null ? sourceNavigator.GetOpenActionLabel(source) : source.FilePath ?? source.DisplayText)
            : null;

        Filter = new FilterMatcher();
        if (initialFilterState is not null)
        {
            Filter.ApplyState(initialFilterState.Filter, notify: false);
            ShowInactiveFrames = initialFilterState.ShowInactiveFrames;
        }

        Filter.FilterChanged += OnFilterChanged;
        _subscriptions.Add(Disposable.Create(() => Filter.FilterChanged -= OnFilterChanged));

        AddClassCommand = new RelayCommand(AddClass);
        AddPseudoClassCommand = new RelayCommand(AddPseudoClass);
        OpenSourceCommand = new RelayCommand(OpenSource, () => CanOpenSource);
        CopySourcePathCommand = new RelayCommand(CopySourcePath, () => SourceLocation is not null);

        if (_styledElement is not null)
        {
            _subscriptions.Add(AvaloniaInternals.SubscribeClassesChanged(_styledElement.Classes, OnClassesChanged));
            RefreshClasses();
            DiscoverPseudoClasses();
            BuildValueFrames(clipboardProvider, navigateToProperty);
            RefreshFramesState();
        }

        _target.PropertyChanged += OnTargetPropertyChanged;
        _subscriptions.Add(Disposable.Create(() => _target.PropertyChanged -= OnTargetPropertyChanged));
    }

    public string ElementHeader { get; }

    public SourceLocation? SourceLocation { get; }

    public string? SourceText { get; }

    public bool HasSource => !string.IsNullOrEmpty(SourceText);

    public bool CanOpenSource { get; }

    public string? SourceActionToolTip { get; }

    public bool HasStyledElement => _styledElement is not null;

    public ObservableCollection<StyleClassEntry> Classes { get; } = [];

    public ObservableCollection<PseudoClassItem> PseudoClasses { get; } = [];

    public ObservableCollection<ValueFrameItem> AppliedFrames { get; } = [];

    public FilterMatcher Filter { get; }

    public StylesFilterState CaptureFilterState()
    {
        return new StylesFilterState(Filter.CaptureState(), ShowInactiveFrames);
    }

    public bool FreezeFrames
    {
        get;
        set
        {
            if (SetProperty(ref field, value) && !value)
            {
                if (_frameRefreshScheduler.IsHeld)
                {
                    _frameRefreshScheduler.Request();
                }
                else
                {
                    _frameRefreshScheduler.CancelPending();
                    RefreshFramesState();
                }
            }
        }
    }

    public bool ShowInactiveFrames
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                ApplyFiltersAndVisibility();
            }
        }
    }

    public string FramesStatus
    {
        get;
        private set => SetProperty(ref field, value);
    } = string.Empty;

    public string NewClassName
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                ClassEditError = null;
            }
        }
    } = string.Empty;

    public string? ClassEditError
    {
        get => _classEditError;
        private set
        {
            if (SetProperty(ref _classEditError, value))
            {
                RaisePropertyChanged(nameof(HasClassEditError));
            }
        }
    }

    public bool HasClassEditError => !string.IsNullOrEmpty(_classEditError);

    public string NewPseudoClassName
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                PseudoClassEditError = null;
            }
        }
    } = string.Empty;

    public string? PseudoClassEditError
    {
        get => _pseudoClassEditError;
        private set
        {
            if (SetProperty(ref _pseudoClassEditError, value))
            {
                RaisePropertyChanged(nameof(HasPseudoClassEditError));
            }
        }
    }

    public bool HasPseudoClassEditError => !string.IsNullOrEmpty(_pseudoClassEditError);

    public ICommand AddClassCommand { get; }

    public ICommand AddPseudoClassCommand { get; }

    public RelayCommand OpenSourceCommand { get; }

    public RelayCommand CopySourcePathCommand { get; }

    public void AddClass()
    {
        if (_styledElement is null)
        {
            return;
        }

        var normalized = NewClassName.Trim();
        if (normalized.StartsWith('.'))
        {
            normalized = normalized[1..].Trim();
        }

        if (normalized.Length == 0)
        {
            ClassEditError = "Class name is required.";
            return;
        }

        if (normalized.StartsWith(':'))
        {
            ClassEditError = "Pseudo classes belong in :hov below.";
            return;
        }

        if (_styledElement.Classes.Contains(normalized))
        {
            ClassEditError = $"Class '.{normalized}' already exists.";
            return;
        }

        _styledElement.Classes.Add(normalized);
        _mutationRecorder.RecordMutation(
            new PropertyMutationRecord(
                _styledElement,
                $"{ElementHeader}.Classes.{normalized}",
                normalized,
                null,
                OldValue: false,
                NewValue: true,
                DateTimeOffset.Now,
                RootTarget: _styledElement,
                EntryKind: PropertyEntryKind.ClrProperty,
                MutationKind: PropertyMutationKind.StyleClassAdd));

        NewClassName = string.Empty;
        ClassEditError = null;
    }

    public void RemoveClass(string className)
    {
        if (_styledElement is null)
        {
            return;
        }

        var hadClass = _styledElement.Classes.Contains(className);
        _styledElement.Classes.Remove(className);
        if (hadClass)
        {
            _mutationRecorder.RecordMutation(
                new PropertyMutationRecord(
                    _styledElement,
                    $"{ElementHeader}.Classes.{className}",
                    className,
                    null,
                    OldValue: true,
                    NewValue: false,
                    DateTimeOffset.Now,
                    RootTarget: _styledElement,
                    EntryKind: PropertyEntryKind.ClrProperty,
                    MutationKind: PropertyMutationKind.StyleClassRemove));
        }

        ClassEditError = null;
    }

    private void OpenSource()
    {
        if (SourceLocation is not { } location || _sourceNavigator is null)
        {
            return;
        }

        _sourceNavigator.Open(location);
    }

    private void CopySourcePath()
    {
        if (SourceLocation is not { } location || _clipboardProvider?.Invoke() is not { } clipboard)
        {
            return;
        }

        var text = !string.IsNullOrEmpty(location.FilePath)
            ? (location.LineNumber > 0 ? $"{location.FilePath}:{location.LineNumber}" : location.FilePath)
            : location.DisplayText;
        clipboard.SetTextAsync(text).Detach("Failed to copy source path to clipboard.");
    }

    public void AddPseudoClass()
    {
        if (_styledElement is null)
        {
            return;
        }

        var normalized = NewPseudoClassName.Trim();
        if (normalized.Length > 0 && !normalized.StartsWith(':'))
        {
            normalized = ":" + normalized;
        }

        if (normalized.Length <= 1)
        {
            PseudoClassEditError = "Pseudo class name is required.";
            return;
        }

        var item = EnsurePseudoClassItem(_styledElement, normalized);
        item.IsActive = true;
        if (item.Error is not null)
        {
            PseudoClassEditError = item.Error;
            return;
        }

        NewPseudoClassName = string.Empty;
        PseudoClassEditError = null;
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        _subscriptions.Dispose();
    }

    private void OnClassesChanged()
    {
        if (_isDisposed)
        {
            return;
        }

        _classesRefreshScheduler.Request();
        _frameRefreshScheduler.Request();
    }

    private void OnTargetPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        _frameRefreshScheduler.Request();
    }

    private void OnFilterChanged(object? sender, EventArgs e)
    {
        ApplyFiltersAndVisibility();
    }

    private void RefreshClasses()
    {
        if (_styledElement is null)
        {
            return;
        }

        Classes.Clear();
        foreach (var className in _styledElement.Classes)
        {
            if (!className.StartsWith(':'))
            {
                Classes.Add(new StyleClassEntry(className, RemoveClass));
            }
        }
    }

    private void DiscoverPseudoClasses()
    {
        if (_styledElement is null)
        {
            return;
        }

        var attributes = _styledElement.GetType().GetCustomAttributes<PseudoClassesAttribute>(inherit: true);
        foreach (var attr in attributes)
        {
            foreach (var name in attr.PseudoClasses)
            {
                EnsurePseudoClassItem(_styledElement, name);
            }
        }

        SyncPseudoClasses();
    }

    private void SyncPseudoClasses()
    {
        if (_styledElement is null)
        {
            return;
        }

        foreach (var className in _styledElement.Classes)
        {
            if (className.StartsWith(':'))
            {
                EnsurePseudoClassItem(_styledElement, className);
            }
        }

        foreach (var pseudoClass in PseudoClasses)
        {
            pseudoClass.SyncFromElement();
        }
    }

    private PseudoClassItem EnsurePseudoClassItem(StyledElement styledElement, string name)
    {
        foreach (var pseudoClass in PseudoClasses)
        {
            if (string.Equals(pseudoClass.Name, name, StringComparison.Ordinal))
            {
                return pseudoClass;
            }
        }

        var item = new PseudoClassItem(name, styledElement);
        PseudoClasses.Add(item);
        return item;
    }

    private void BuildValueFrames(Func<IClipboard?>? clipboardProvider, Action<AvaloniaProperty> navigateToProperty)
    {
        if (_styledElement is null)
        {
            return;
        }

        // ValueStore.AppliedFrames is ordered earliest-declared first while Avalonia resolves
        // same-priority ties last-declared-wins; LINQ OrderBy is stable, so reverse first to put winners first.
        var frames = AvaloniaInternals.GetStyleValueFrames(_styledElement).Reverse().OrderBy(static frame => frame.Priority);
        Action<object>? revealOnTarget = _revealResource is { } callback
            ? key => callback(_target, key)
            : null;
        foreach (var frame in frames)
        {
            AppliedFrames.Add(new ValueFrameItem(
                _styledElement,
                frame,
                clipboardProvider,
                navigateToProperty,
                _sourceLocator,
                _sourceNavigator,
                revealOnTarget));
        }
    }

    private void RefreshFramesState()
    {
        if (_isDisposed || _styledElement is null)
        {
            return;
        }

        var activeSetters = new HashSet<AvaloniaProperty>();
        foreach (var frame in AppliedFrames)
        {
            frame.SyncIsActive();
            foreach (var setter in frame.Setters)
            {
                if (frame.IsActive && activeSetters.Add(setter.Property))
                {
                    setter.IsActive = true;
                }
                else
                {
                    setter.IsActive = false;
                }
            }
        }

        ApplyFiltersAndVisibility();
    }

    private void ApplyFiltersAndVisibility()
    {
        var activeCount = 0;
        foreach (var frame in AppliedFrames)
        {
            if (frame.IsActive)
            {
                activeCount++;
            }

            var hasVisibleSetter = false;
            foreach (var setter in frame.Setters)
            {
                var matches = Filter.Matches(setter.Name);
                setter.IsVisible = matches;
                hasVisibleSetter |= matches;
            }

            frame.IsVisible = hasVisibleSetter && (ShowInactiveFrames || frame.IsActive);
        }

        FramesStatus = $"{activeCount}/{AppliedFrames.Count} active";
    }
}