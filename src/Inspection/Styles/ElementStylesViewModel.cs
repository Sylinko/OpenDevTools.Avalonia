using System.Collections.ObjectModel;
using System.Reflection;
using System.Windows.Input;
using Avalonia.Controls.Metadata;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using ClassicDiagnostics.Avalonia.Common;
using ClassicDiagnostics.Avalonia.Internals;
using ClassicDiagnostics.Avalonia.Services.SourceMapping;

namespace ClassicDiagnostics.Avalonia.Inspection.Styles;

internal sealed class ElementStylesViewModel : ObservableObject, IDisposable
{
    private readonly AvaloniaObject _target;
    private readonly StyledElement? _styledElement;
    private readonly CompositeDisposable _subscriptions = new();
    private string? _classEditError;
    private string? _pseudoClassEditError;
    private bool _isDisposed;

    public ElementStylesViewModel(
        AvaloniaObject target,
        ISourceLocator sourceLocator,
        IClipboard? clipboard,
        Action<AvaloniaProperty> navigateToProperty)
    {
        _target = target ?? throw new ArgumentNullException(nameof(target));
        _styledElement = target as StyledElement;

        var typeName = target.GetType().Name;
        var elementName = _styledElement?.Name;
        ElementHeader = string.IsNullOrEmpty(elementName) ? typeName : $"{typeName}#{elementName}";

        var source = sourceLocator.Locate(target);
        SourceText = source?.DisplayText;

        Filter = new FilterMatcher();
        Filter.FilterChanged += OnFilterChanged;
        _subscriptions.Add(new ActionDisposable(() => Filter.FilterChanged -= OnFilterChanged));

        AddClassCommand = new RelayCommand(AddClass);
        AddPseudoClassCommand = new RelayCommand(AddPseudoClass);

        if (_styledElement is not null)
        {
            _subscriptions.Add(AvaloniaInternals.SubscribeClassesChanged(_styledElement.Classes, OnClassesChanged));
            RefreshClasses();
            DiscoverPseudoClasses();
            BuildValueFrames(clipboard, navigateToProperty);
            RefreshFramesState();
        }

        _target.PropertyChanged += OnTargetPropertyChanged;
        _subscriptions.Add(new ActionDisposable(() => _target.PropertyChanged -= OnTargetPropertyChanged));
    }

    public string ElementHeader { get; }

    public string? SourceText { get; }

    public bool HasSource => !string.IsNullOrEmpty(SourceText);

    public bool HasStyledElement => _styledElement is not null;

    public ObservableCollection<StyleClassEntry> Classes { get; } = [];

    public ObservableCollection<PseudoClassItem> PseudoClasses { get; } = [];

    public ObservableCollection<ValueFrameItem> AppliedFrames { get; } = [];

    public FilterMatcher Filter { get; }

    public bool FreezeFrames
    {
        get;
        set
        {
            if (SetProperty(ref field, value) && !value)
            {
                RefreshFramesState();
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
        NewClassName = string.Empty;
        ClassEditError = null;
        RefreshClasses();
    }

    public void RemoveClass(string className)
    {
        if (_styledElement is null)
        {
            return;
        }

        _styledElement.Classes.Remove(className);
        ClassEditError = null;
        RefreshClasses();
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
        RefreshClasses();
        SyncPseudoClasses();

        if (!FreezeFrames)
        {
            Dispatcher.UIThread.Post(RefreshFramesState);
        }
    }

    private void OnTargetPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (!FreezeFrames)
        {
            RefreshFramesState();
        }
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

    private void BuildValueFrames(IClipboard? clipboard, Action<AvaloniaProperty> navigateToProperty)
    {
        if (_styledElement is null)
        {
            return;
        }

        var frames = AvaloniaInternals.GetStyleValueFrames(_styledElement).OrderBy(frame => frame.Priority);
        foreach (var frame in frames)
        {
            AppliedFrames.Add(new ValueFrameItem(_styledElement, frame, clipboard, navigateToProperty));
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