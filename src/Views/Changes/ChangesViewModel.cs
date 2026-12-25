using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using System.Text;
using Avalonia.Input.Platform;
using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Inspection.Properties.ValueSource;
using OpenDevTools.Avalonia.Services;
using OpenDevTools.Avalonia.Services.AiExport;
using OpenDevTools.Avalonia.Services.Changes;
using OpenDevTools.Avalonia.Services.SourceMapping;

namespace OpenDevTools.Avalonia.Views.Changes;

internal enum ChangesGroupMode
{
    ByElement,
    ByFile,
}

internal enum ChangesPreviewTab
{
    AiPrompt,
    Xaml,
    Source,
}

internal sealed class ChangeItemViewModel : ObservableObject
{
    private readonly DevToolsChangeLedger _ledger;
    private readonly Action _selectionChangedCallback;
    private readonly Action<object, AvaloniaProperty?> _locateElementCallback;
    private bool _isSyncingSelection;

    public ChangeItemViewModel(
        ChangeEntry entry,
        bool showElementLabel,
        ChangeConflictGroup? conflictGroup,
        SourceAttributePeek? markupPeek,
        DevToolsChangeLedger ledger,
        ChangeExportService exportService,
        Action<string, string> copyText,
        Action<ChangeItemViewModel> focusCallback,
        Action selectionChangedCallback,
        Action<object, AvaloniaProperty?> locateElementCallback)
    {
        Entry = entry;
        ShowElementLabel = showElementLabel;
        _ledger = ledger;
        _selectionChangedCallback = selectionChangedCallback;
        _locateElementCallback = locateElementCallback;

        PropertyDisplayName = FormatPropertyDisplayName(entry);
        (OriginLabel, OriginToolTip) = BuildOriginInfo(entry);

        if (!entry.IsStyleClassChange)
        {
            OldColorSwatch = ExtractBrush(entry.OriginalValue);
            if (!entry.IsCleared)
            {
                NewColorSwatch = ExtractBrush(entry.CurrentValue);
            }
        }

        if (conflictGroup is not null)
        {
            HasConflict = true;
            ConflictToolTip = BuildConflictToolTip(entry, conflictGroup);
        }

        if (markupPeek is { IsMarkupExtension: true } && entry.CurrentExpression is null)
        {
            HasMarkupWarning = true;
            MarkupWarningToolTip = $"Source currently uses {markupPeek.RawValue}";
        }

        ToggleDoneCommand = new RelayCommand(ToggleDone);
        CopyXamlCommand = new RelayCommand(() => copyText(exportService.FormatEntryXaml(Entry), "Copied XAML"));
        RevertCommand = new RelayCommand(() => _ledger.Revert(Entry), () => CanRevert);
        FocusCommand = new RelayCommand(() => focusCallback(this));
        LocateElementCommand = new RelayCommand(LocateElement, () => CanLocateElement);
    }

    public ChangeEntry Entry { get; }

    public bool ShowElementLabel { get; }

    public string ElementLabel => ShowElementLabel && Entry.EffectiveSourceLocation is { LineNumber: > 0 } loc
        ? $"{Entry.RootElementDescription}:{loc.LineNumber}"
        : Entry.RootElementDescription;

    public string PropertyDisplayName { get; }

    public TextDecorationCollection? PropertyTextDecorations => IsDone ? TextDecorations.Strikethrough : null;

    public string OriginLabel { get; }

    public bool HasOriginLabel => !string.IsNullOrEmpty(OriginLabel);

    public string? OriginToolTip { get; }

    public string OldValueText => Entry.OldValueSummary;

    public string NewValueText => Entry.NewValueSummary;

    public IBrush? OldColorSwatch { get; }

    public bool HasOldColorSwatch => OldColorSwatch is not null;

    public IBrush? NewColorSwatch { get; }

    public bool HasNewColorSwatch => NewColorSwatch is not null;

    public bool IsStyleClassChange => Entry.IsStyleClassChange;

    public bool IsPropertyChange => !Entry.IsStyleClassChange;

    public bool IsClassAdded => Entry is { IsStyleClassChange: true, CurrentClassPresent: true };

    public bool IsClassRemoved => Entry is { IsStyleClassChange: true, CurrentClassPresent: false };

    public string ClassDeltaText => IsClassAdded ? $"+.{Entry.PropertyName}" : $"-.{Entry.PropertyName}";

    public bool HasConflict { get; }

    public string? ConflictToolTip { get; }

    public bool HasMarkupWarning { get; }

    public string? MarkupWarningToolTip { get; }

    public bool IsUnloaded => !Entry.IsTargetAlive;

    public bool IsDone => Entry.IsApplied;

    public double RowOpacity => IsDone ? 0.56 : 1.0;

    public bool CanRevert => Entry.CanRevert;

    public string RevertToolTip => CanRevert
        ? (Entry.OriginalExpression is not null ? "Undo live change (restore original expression)" : "Undo live change")
        : (Entry.RevertDisabledReason ?? "Cannot undo live change");

    public bool CanLocateElement => Entry.RootTargetRef.TryGetTarget(out _);

    public string DoneToolTip => IsDone ? "Mark as pending" : "Mark as done (keeps live change)";

    public bool IsSelectedForExport
    {
        get => Entry.IsSelectedForExport;
        set
        {
            if (Entry.IsSelectedForExport == value)
            {
                return;
            }

            Entry.IsSelectedForExport = value;
            RaisePropertyChanged();
            if (!_isSyncingSelection)
            {
                _selectionChangedCallback();
            }
        }
    }

    public bool IsFocused
    {
        get;
        set => SetProperty(ref field, value);
    }

    public ICommand ToggleDoneCommand { get; }

    public ICommand CopyXamlCommand { get; }

    public RelayCommand RevertCommand { get; }

    public ICommand FocusCommand { get; }

    public RelayCommand LocateElementCommand { get; }

    public void SetSelectedForExportSilently(bool isSelected)
    {
        _isSyncingSelection = true;
        try
        {
            if (Entry.IsSelectedForExport != isSelected)
            {
                Entry.IsSelectedForExport = isSelected;
                RaisePropertyChanged(nameof(IsSelectedForExport));
            }
        }
        finally
        {
            _isSyncingSelection = false;
        }
    }

    private void ToggleDone()
    {
        if (IsDone)
        {
            _ledger.MarkPending([Entry.Id]);
        }
        else
        {
            _ledger.MarkApplied([Entry.Id]);
        }
    }

    private void LocateElement()
    {
        if (Entry.RootTargetRef.TryGetTarget(out var rootTarget))
        {
            _locateElementCallback(rootTarget, Entry.AvaloniaProperty);
        }
    }

    private static string FormatPropertyDisplayName(ChangeEntry entry)
    {
        if (entry.IsStyleClassChange)
        {
            return "Classes";
        }

        if (entry.IsSubObjectChange)
        {
            var path = entry.PropertyPath;
            var descPrefix = entry.RootElementDescription + ".";
            if (path.StartsWith(descPrefix, StringComparison.Ordinal))
            {
                return path[descPrefix.Length..];
            }

            var typePrefix = entry.RootElementTypeName + ".";
            if (path.StartsWith(typePrefix, StringComparison.Ordinal))
            {
                return path[typePrefix.Length..];
            }

            return path;
        }

        if (entry is { IsAttached: true, AvaloniaProperty: { } ap })
        {
            var dotIndex = entry.PropertyName.IndexOf('.');
            var baseName = dotIndex >= 0 ? entry.PropertyName[(dotIndex + 1)..] : entry.PropertyName;
            return $"{ap.OwnerType.Name}.{baseName}";
        }

        return entry.PropertyName;
    }

    private static (string Label, string? ToolTip) BuildOriginInfo(ChangeEntry entry)
    {
        if (entry.IsStyleClassChange)
        {
            return (string.Empty, null);
        }

        if (entry.IsResourceDictionaryTarget)
        {
            var sb = new StringBuilder();
            sb.Append("Resource in ");
            sb.Append(!string.IsNullOrEmpty(entry.ResourceOwnerLabel) ? entry.ResourceOwnerLabel : entry.TargetDescription);
            if (entry.ResourceThemeVariant is { } themeVariant)
            {
                sb.Append(" (").Append(themeVariant).Append(')');
            }

            if (!entry.OriginallyHadDictionaryKey)
            {
                sb.Append(" — new local override");
            }

            return ("Resource", sb.ToString());
        }

        if (entry.Context.StyleProvenance is { } provenance)
        {
            var sb = new StringBuilder();
            sb.Append("Style: ").Append(provenance.SelectorDescription);
            if (provenance.SourceLocation is { } styleLoc)
            {
                sb.Append(" @ ").Append(styleLoc.DisplayText);
            }

            if (!string.IsNullOrEmpty(provenance.OriginalExpression))
            {
                sb.Append(" (").Append(provenance.OriginalExpression).Append(')');
            }

            return ("Style", sb.ToString());
        }

        if (entry.OriginalExpression is { } origExpr)
        {
            var label = origExpr.Kind switch
            {
                PropertyExpressionKind.DynamicResource => "Resource",
                PropertyExpressionKind.CompiledBinding or PropertyExpressionKind.ReflectionBinding or PropertyExpressionKind.Binding => "Binding",
                PropertyExpressionKind.TemplateBinding => "Template",
                PropertyExpressionKind.MultiBinding => "MultiBinding",
                PropertyExpressionKind.Observable => "Observable",
                _ => "Expr",
            };
            return (label, $"Original expression: {origExpr.XamlText}");
        }

        if (entry.OriginalPriority is { } priority)
        {
            var label = priority switch
            {
                BindingPriority.LocalValue => "Local",
                BindingPriority.Style or BindingPriority.StyleTrigger => "Style",
                BindingPriority.Template => "Template",
                BindingPriority.Inherited => "Inherited",
                BindingPriority.Animation => "Animation",
                BindingPriority.Unset => string.Empty,
                _ => priority.ToString(),
            };
            return (label, string.IsNullOrEmpty(label) ? null : $"Original priority: {priority}");
        }

        if (entry.AvaloniaProperty is null)
        {
            return ("CLR", "CLR property or field");
        }

        return (string.Empty, null);
    }

    private static IBrush? ExtractBrush(object? value)
    {
        return value switch
        {
            IBrush brush => brush,
            Color color => new SolidColorBrush(color),
            _ => null,
        };
    }

    private static string BuildConflictToolTip(ChangeEntry self, ChangeConflictGroup conflictGroup)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Multiple instances modified at {conflictGroup.SourceLocation.DisplayText}:");
        for (var i = 0; i < conflictGroup.ConflictingEntries.Count; i++)
        {
            var item = conflictGroup.ConflictingEntries[i];
            if (sb.Length > 0 && i > 0)
            {
                sb.AppendLine();
            }

            var label = !string.IsNullOrEmpty(item.Context.DataContextTypeName)
                ? item.Context.DataContextTypeName
                : item.RootElementDescription;
            var marker = item.Id == self.Id ? " (this)" : string.Empty;
            sb.Append($"- Instance {i + 1} ({label}){marker}: {item.OldValueSummary} → {item.NewValueSummary}");
        }

        return sb.ToString();
    }
}

internal sealed class ChangeGroupViewModel : ObservableObject
{
    private readonly DevToolsChangeLedger _ledger;
    private readonly ChangeExportService _exportService;
    private readonly ISourceNavigationService _sourceNavigator;
    private readonly Action<string, string> _copyText;
    private readonly Action<string, bool> _expandedChangedCallback;
    private readonly Action _selectionChangedCallback;
    private bool _isSyncingSelection;
    private bool _isExpanded;
    private bool? _isGroupSelected;

    public ChangeGroupViewModel(
        string key,
        string title,
        string? subtitle,
        SourceLocation? sourceLocation,
        bool isUsingAncestorSource,
        string? ancestorDescription,
        object? rootTarget,
        IReadOnlyList<ChangeItemViewModel> items,
        bool isExpanded,
        DevToolsChangeLedger ledger,
        ChangeExportService exportService,
        ISourceNavigationService sourceNavigator,
        Action<string, string> copyText,
        Action<ChangeGroupViewModel> focusCallback,
        Action<object> locateElementCallback,
        Action<string, bool> expandedChangedCallback,
        Action selectionChangedCallback,
        string? customSourceLinkText = null)
    {
        Key = key;
        Title = title;
        Subtitle = subtitle;
        SourceLocation = sourceLocation;
        IsUsingAncestorSource = isUsingAncestorSource;
        _isExpanded = isExpanded;
        _ledger = ledger;
        _exportService = exportService;
        _sourceNavigator = sourceNavigator;
        _copyText = copyText;
        _expandedChangedCallback = expandedChangedCallback;
        _selectionChangedCallback = selectionChangedCallback;
        Items = [.. items];

        var rootRef = rootTarget is not null ? new WeakReference<object>(rootTarget) : null;
        CanLocateElement = rootRef is not null;

        if (sourceLocation is not null)
        {
            SourceLinkText = !string.IsNullOrEmpty(customSourceLinkText)
                ? customSourceLinkText
                : isUsingAncestorSource
                    ? $"via {sourceLocation.DisplayText}"
                    : sourceLocation.DisplayText;
            CanOpenSource = _sourceNavigator.CanOpen(sourceLocation);
            SourceToolTip = BuildSourceToolTip(sourceLocation, isUsingAncestorSource, ancestorDescription, CanOpenSource, _sourceNavigator);
        }

        PendingCount = items.Count(static i => !i.IsDone);
        HasConflicts = items.Any(static i => i.HasConflict);
        CanRevertGroup = items.Any(static i => i.CanRevert);
        SyncGroupSelection();

        ToggleExpandCommand = new RelayCommand(() => IsExpanded = !IsExpanded);
        OpenSourceCommand = new RelayCommand(OpenSource, () => CanOpenSource);
        CopySourcePathCommand = new RelayCommand(CopySourcePath, () => SourceLocation is not null);
        LocateElementCommand = new RelayCommand(() =>
        {
            if (rootRef is not null && rootRef.TryGetTarget(out var target))
            {
                locateElementCallback(target);
            }
        }, () => CanLocateElement);
        MarkGroupDoneCommand = new RelayCommand(ToggleGroupDone);
        RevertGroupCommand = new RelayCommand(RevertGroup, () => CanRevertGroup);
        CopyGroupXamlCommand = new RelayCommand(CopyGroupXaml);
        FocusGroupCommand = new RelayCommand(() => focusCallback(this));
    }

    public string Key { get; }

    public string Title { get; }

    public string? Subtitle { get; }

    public bool HasSubtitle => !string.IsNullOrEmpty(Subtitle);

    public SourceLocation? SourceLocation { get; }

    public bool IsUsingAncestorSource { get; }

    public string? SourceLinkText { get; }

    public bool HasSourceLink => !string.IsNullOrEmpty(SourceLinkText);

    public bool CanOpenSource { get; }

    public string? SourceToolTip { get; }

    public bool CanLocateElement { get; }

    public int TotalCount => Items.Count;

    public string CollapsedCountText => TotalCount == 1 ? "1 change" : $"{TotalCount} changes";

    public int PendingCount { get; }

    public bool AllDone => PendingCount == 0;

    public string MarkGroupDoneToolTip => AllDone ? "Mark group as pending" : "Mark group as done (keeps live changes)";

    public bool HasConflicts { get; }

    public bool CanRevertGroup { get; }

    public ObservableCollection<ChangeItemViewModel> Items { get; }

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (SetProperty(ref _isExpanded, value))
            {
                _expandedChangedCallback(Key, value);
            }
        }
    }

    public bool? IsGroupSelected
    {
        get => _isGroupSelected;
        set
        {
            if (_isSyncingSelection)
            {
                return;
            }

            var target = value == true;
            if (_isGroupSelected == target)
            {
                return;
            }

            _isGroupSelected = target;
            RaisePropertyChanged();

            foreach (var item in Items)
            {
                item.SetSelectedForExportSilently(target);
            }

            _selectionChangedCallback();
        }
    }

    public ICommand ToggleExpandCommand { get; }

    public RelayCommand OpenSourceCommand { get; }

    public RelayCommand CopySourcePathCommand { get; }

    public RelayCommand LocateElementCommand { get; }

    public ICommand MarkGroupDoneCommand { get; }

    public RelayCommand RevertGroupCommand { get; }

    public ICommand CopyGroupXamlCommand { get; }

    public ICommand FocusGroupCommand { get; }

    public void SyncGroupSelection()
    {
        bool? nextState;
        if (Items.Count == 0)
        {
            nextState = false;
        }
        else
        {
            var selectedCount = Items.Count(static i => i.IsSelectedForExport);
            nextState = selectedCount == 0
                ? false
                : selectedCount == Items.Count
                    ? true
                    : null;
        }

        _isSyncingSelection = true;
        try
        {
            if (_isGroupSelected != nextState)
            {
                _isGroupSelected = nextState;
                RaisePropertyChanged(nameof(IsGroupSelected));
            }
        }
        finally
        {
            _isSyncingSelection = false;
        }
    }

    private void OpenSource()
    {
        if (SourceLocation is not null)
        {
            _sourceNavigator.Open(SourceLocation);
        }
    }

    private void CopySourcePath()
    {
        if (SourceLocation is not { } location)
        {
            return;
        }

        var text = !string.IsNullOrEmpty(location.FilePath)
            ? location.LineNumber > 0 ? $"{location.FilePath}:{location.LineNumber}" : location.FilePath
            : location.DisplayText;
        _copyText(text, "Copied path");
    }

    private void ToggleGroupDone()
    {
        var ids = Items.Select(static i => i.Entry.Id).ToArray();
        if (AllDone)
        {
            _ledger.MarkPending(ids);
        }
        else
        {
            _ledger.MarkApplied(ids);
        }
    }

    private void RevertGroup()
    {
        foreach (var item in Items.ToArray())
        {
            if (item.CanRevert)
            {
                _ledger.Revert(item.Entry);
            }
        }
    }

    private void CopyGroupXaml()
    {
        var entries = Items.Select(static i => i.Entry).ToList();
        var snippet = _exportService.ExportXamlSnippets(entries);
        if (!string.IsNullOrEmpty(snippet))
        {
            _copyText(snippet, "Copied XAML");
        }
    }

    private static string BuildSourceToolTip(
        SourceLocation location,
        bool isUsingAncestorSource,
        string? ancestorDescription,
        bool canOpen,
        ISourceNavigationService navigator)
    {
        var prefix = isUsingAncestorSource
            ? string.IsNullOrEmpty(ancestorDescription) ? "Nearest ancestor source: " : $"No direct source — via {ancestorDescription}: "
            : string.Empty;
        var detail = canOpen
            ? navigator.GetOpenActionLabel(location)
            : location.FilePath ?? location.DisplayText;
        return prefix + detail;
    }
}

internal sealed class ChangesViewModel : ActivatableViewModel
{
    private readonly DevToolsSession _session;
    private readonly Func<IClipboard?> _clipboardProvider;
    private readonly Action<object, AvaloniaProperty?> _navigateToElement;
    private readonly HashSet<string> _collapsedGroupKeys = new(StringComparer.Ordinal);
    private readonly DebounceExecutor<DispatcherDebounceTimer> _promptNoteDebouncer;
    private ChangesGroupMode _groupMode = ChangesGroupMode.ByElement;
    private ChangesPreviewTab _previewTab = ChangesPreviewTab.AiPrompt;
    private bool _showPending = true;
    private bool _showDone = true;
    private bool _showConflicts = true;
    private bool _showUnloaded = true;
    private string _promptUserNote = string.Empty;
    private bool _includeTreePath = true;
    private bool _includeSourceSnippet = true;
    private bool _includeOriginDetails = true;
    private bool _hasPendingPromptNoteRefresh;
    private AiExportResult? _lastAiExportResult;
    private Guid? _focusedEntryId;
    private ChangeItemViewModel? _focusedItem;
    private bool _isRefreshPending;

    public ChangesViewModel(
        DevToolsSession session,
        Func<IClipboard?> clipboardProvider,
        Action<object> navigateToElement)
        : this(session, clipboardProvider, (target, _) => navigateToElement(target))
    {
    }

    public ChangesViewModel(
        DevToolsSession session,
        Func<IClipboard?> clipboardProvider,
        Action<object, AvaloniaProperty?> navigateToElement)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _clipboardProvider = clipboardProvider ?? throw new ArgumentNullException(nameof(clipboardProvider));
        _navigateToElement = navigateToElement ?? throw new ArgumentNullException(nameof(navigateToElement));

        Filter = new FilterMatcher();
        Filter.FilterChanged += OnFilterChanged;
        LifetimeDisposables.Add(Disposable.Create(() => Filter.FilterChanged -= OnFilterChanged));

        _session.ChangeLedger.EntriesChanged += OnLedgerEntriesChanged;
        LifetimeDisposables.Add(Disposable.Create(() => _session.ChangeLedger.EntriesChanged -= OnLedgerEntriesChanged));
        LifetimeDisposables.SubscribePropertyChanged(_session.Settings, OnSettingsPropertyChanged);

        _promptNoteDebouncer = new DebounceExecutor<DispatcherDebounceTimer>(
            RefreshExportPreviews,
            TimeSpan.FromMilliseconds(150));

        LifetimeDisposables.Add(AiCopyFeedback);
        LifetimeDisposables.Add(XamlCopyFeedback);

        AiActions =
        [
            new AiCopyMenuAction("Copy XAML Snippets", DevIconKind.FileCode, CopyXaml, () => SelectedExportCount > 0, Hint: "XAML"),
        ];

        CopyAiPromptCommand = new RelayCommand(CopyAiPrompt, () => SelectedExportCount > 0);
        CopyXamlCommand = new RelayCommand(CopyXaml, () => SelectedExportCount > 0);
        CopyActivePreviewCommand = new RelayCommand(CopyActivePreview, () => !string.IsNullOrEmpty(GetActivePreviewText()));
        SelectAllCommand = new RelayCommand(() => SetAllVisibleSelected(true), () => Groups.Count > 0);
        SelectNoneCommand = new RelayCommand(() => SetAllVisibleSelected(false), () => Groups.Count > 0);
        ClearDoneCommand = new RelayCommand(() => _session.ChangeLedger.ClearApplied(), () => DoneCount > 0);
        PruneUnloadedCommand = new RelayCommand(() => _session.ChangeLedger.PruneDeadTargets(), () => HasUnloadedEntries);
        RevertAllCommand = new RelayCommand(RevertAllWithUndo, () => HasRevertibleChanges);
        OpenActiveSourceCommand = new RelayCommand(OpenActiveSource, () => CanOpenActiveSource);
        CopyActiveSourcePathCommand = new RelayCommand(CopyActiveSourcePath, () => ActiveSourceLocation is not null);

        _isRefreshPending = true;
        IsViewActive = true;
    }

    public FilterMatcher Filter { get; }

    public BulkObservableCollection<ChangeGroupViewModel> Groups { get; } = [];

    public ChangesGroupMode GroupMode
    {
        get => _groupMode;
        set
        {
            if (SetProperty(ref _groupMode, value))
            {
                RefreshFromLedger();
            }
        }
    }

    public ChangesPreviewTab PreviewTab
    {
        get => _previewTab;
        set
        {
            if (SetProperty(ref _previewTab, value))
            {
                RaisePropertyChanged(nameof(IsAiPromptTab));
                RaisePropertyChanged(nameof(IsXamlTab));
                RaisePropertyChanged(nameof(IsSourceTab));
                CopyActivePreviewCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool IsAiPromptTab => _previewTab == ChangesPreviewTab.AiPrompt;

    public bool IsXamlTab => _previewTab == ChangesPreviewTab.Xaml;

    public bool IsSourceTab => _previewTab == ChangesPreviewTab.Source;

    public bool ShowPending
    {
        get => _showPending;
        set
        {
            if (SetProperty(ref _showPending, value))
            {
                RaisePropertyChanged(nameof(HasCustomFilterOptions));
                RefreshFromLedger();
            }
        }
    }

    public bool ShowDone
    {
        get => _showDone;
        set
        {
            if (SetProperty(ref _showDone, value))
            {
                RaisePropertyChanged(nameof(HasCustomFilterOptions));
                RefreshFromLedger();
            }
        }
    }

    public bool ShowConflicts
    {
        get => _showConflicts;
        set
        {
            if (SetProperty(ref _showConflicts, value))
            {
                RaisePropertyChanged(nameof(HasCustomFilterOptions));
                RefreshFromLedger();
            }
        }
    }

    public bool ShowUnloaded
    {
        get => _showUnloaded;
        set
        {
            if (SetProperty(ref _showUnloaded, value))
            {
                RaisePropertyChanged(nameof(HasCustomFilterOptions));
                RefreshFromLedger();
            }
        }
    }

    public bool HasCustomFilterOptions => !_showPending || !_showDone || !_showConflicts || !_showUnloaded;

    public string PromptUserNote
    {
        get => _promptUserNote;
        set
        {
            if (SetProperty(ref _promptUserNote, value))
            {
                _hasPendingPromptNoteRefresh = true;
                _promptNoteDebouncer.Trigger();
            }
        }
    }

    public bool IncludeTreePath
    {
        get => _includeTreePath;
        set
        {
            if (SetProperty(ref _includeTreePath, value))
            {
                RefreshExportPreviews();
            }
        }
    }

    public bool IncludeSourceSnippet
    {
        get => _includeSourceSnippet;
        set
        {
            if (SetProperty(ref _includeSourceSnippet, value))
            {
                RefreshExportPreviews();
            }
        }
    }

    public bool IncludeOriginDetails
    {
        get => _includeOriginDetails;
        set
        {
            if (SetProperty(ref _includeOriginDetails, value))
            {
                RefreshExportPreviews();
            }
        }
    }

    public DevToolsSettingsService Settings => _session.Settings;

    public CopyFeedbackState AiCopyFeedback { get; } = new("Copy Prompt");

    public CopyFeedbackState XamlCopyFeedback { get; } = new("Copy");

    public IReadOnlyList<AiCopyMenuAction> AiActions { get; }

    public string AiBudgetSummaryText
    {
        get;
        private set
        {
            if (SetProperty(ref field, value))
            {
                RaisePropertyChanged(nameof(HasAiBudgetSummary));
            }
        }
    } = string.Empty;

    public bool HasAiBudgetSummary => !string.IsNullOrEmpty(AiBudgetSummaryText);

    public bool IsAiPreviewTruncated
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public bool HasAnyChanges
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public bool HasRevertibleChanges
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public bool HasVisibleGroups
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public bool HasUnloadedEntries
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public int TotalCount
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public int PendingCount
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public int DoneCount
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public int SelectedExportCount
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public int ConflictCount
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public string SummaryText
    {
        get;
        private set => SetProperty(ref field, value);
    } = string.Empty;

    public string AiPromptText
    {
        get;
        private set => SetProperty(ref field, value);
    } = string.Empty;

    public string XamlSnippetsText
    {
        get;
        private set => SetProperty(ref field, value);
    } = string.Empty;

    public ChangeItemViewModel? FocusedItem
    {
        get => _focusedItem;
        private set
        {
            if (ReferenceEquals(_focusedItem, value))
            {
                return;
            }

            if (_focusedItem is not null)
            {
                _focusedItem.IsFocused = false;
            }

            _focusedItem = value;
            _focusedEntryId = value?.Entry.Id;

            if (_focusedItem is not null)
            {
                _focusedItem.IsFocused = true;
            }

            RaisePropertyChanged();
            RefreshSourcePreview();
        }
    }

    public SourceLocation? ActiveSourceLocation
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public IReadOnlyList<SourceSnippetLine> SourceLines
    {
        get;
        private set => SetProperty(ref field, value);
    } = [];

    public bool HasSourceLines
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public string SourceHeaderText
    {
        get;
        private set => SetProperty(ref field, value);
    } = string.Empty;

    public string? SourceTreePathText
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public bool HasSourceTreePath => !string.IsNullOrEmpty(SourceTreePathText);

    public string SourceEmptyMessage
    {
        get;
        private set => SetProperty(ref field, value);
    } = "Select a change to preview its source context.";

    public bool CanOpenActiveSource
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public string? ActiveSourceToolTip
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public RelayCommand CopyAiPromptCommand { get; }

    public RelayCommand CopyXamlCommand { get; }

    public RelayCommand CopyActivePreviewCommand { get; }

    public RelayCommand SelectAllCommand { get; }

    public RelayCommand SelectNoneCommand { get; }

    public RelayCommand ClearDoneCommand { get; }

    public RelayCommand PruneUnloadedCommand { get; }

    public RelayCommand RevertAllCommand { get; }

    public RelayCommand OpenActiveSourceCommand { get; }

    public RelayCommand CopyActiveSourcePathCommand { get; }

    public void RefreshFromLedger()
    {
        if (IsDisposed)
        {
            return;
        }

        var allEntries = _session.ChangeLedger.Entries;
        TotalCount = allEntries.Count;
        HasAnyChanges = allEntries.Count > 0;
        HasRevertibleChanges = allEntries.Any(static e => e.CanRevert);
        PendingCount = allEntries.Count(static e => e is { IsPending: true, IsTargetAlive: true });
        DoneCount = allEntries.Count(static e => e.IsApplied);
        HasUnloadedEntries = allEntries.Any(static e => !e.IsTargetAlive);

        var conflicts = _session.ChangeExportService.DetectConflicts(allEntries);
        ConflictCount = conflicts.Values.Distinct(ReferenceEqualityComparer.Instance).Count();

        var filtered = allEntries
            .Where(e => MatchesVisibilityOptions(e, conflicts) && MatchesFilter(e))
            .ToList();

        var newGroups = BuildGroups(filtered, conflicts);

        Groups.ReplaceAll(newGroups);

        HasVisibleGroups = Groups.Count > 0;

        RestoreOrPickFocusedItem();
        RefreshExportPreviews();
        RaiseCommandStates();
    }

    protected override void OnActivated(CompositeDisposable activeDisposables)
    {
        if (_isRefreshPending)
        {
            _isRefreshPending = false;
            RefreshFromLedger();
        }
    }

    protected override void OnDisposing()
    {
        _promptNoteDebouncer.Dispose();
    }

    internal void FlushPendingPreviewRefresh()
    {
        if (_hasPendingPromptNoteRefresh)
        {
            _hasPendingPromptNoteRefresh = false;
            _promptNoteDebouncer.Cancel();
            RefreshExportPreviews();
        }
    }

    private List<ChangeGroupViewModel> BuildGroups(
        List<ChangeEntry> entries,
        IReadOnlyDictionary<Guid, ChangeConflictGroup> conflicts)
    {
        if (_groupMode == ChangesGroupMode.ByFile)
        {
            return BuildFileGroups(entries, conflicts);
        }

        return BuildElementGroups(entries, conflicts);
    }

    private List<ChangeGroupViewModel> BuildElementGroups(
        List<ChangeEntry> entries,
        IReadOnlyDictionary<Guid, ChangeConflictGroup> conflicts)
    {
        var buckets = new List<GroupBucket>();
        var aliveMap = new Dictionary<object, GroupBucket>(ReferenceEqualityComparer.Instance);
        var deadMap = new Dictionary<string, GroupBucket>(StringComparer.Ordinal);

        foreach (var entry in entries)
        {
            GroupBucket? bucket;
            object? rootObj = null;
            if (entry.RootTargetRef.TryGetTarget(out var aliveRoot))
            {
                rootObj = aliveRoot;
                if (!aliveMap.TryGetValue(aliveRoot, out bucket))
                {
                    var loc = entry.EffectiveSourceLocation;
                    var key = $"el:{entry.RootElementDescription}:{RuntimeHelpers.GetHashCode(aliveRoot)}";
                    bucket = new GroupBucket(key, entry.RootElementDescription, null, loc, entry.IsUsingAncestorSource, entry.Context.NearestAncestorDescription, aliveRoot, []);
                    aliveMap[aliveRoot] = bucket;
                    buckets.Add(bucket);
                }
            }
            else
            {
                var loc = entry.EffectiveSourceLocation;
                var deadKey = $"el-dead:{entry.RootElementDescription}:{loc?.DisplayText ?? "none"}";
                if (!deadMap.TryGetValue(deadKey, out bucket))
                {
                    bucket = new GroupBucket(deadKey, entry.RootElementDescription, "Unloaded", loc, entry.IsUsingAncestorSource, entry.Context.NearestAncestorDescription, null, []);
                    deadMap[deadKey] = bucket;
                    buckets.Add(bucket);
                }
            }

            if (rootObj is not null && bucket.RootTarget is null)
            {
                bucket = bucket with { RootTarget = rootObj };
            }

            bucket.Entries.Add(entry);
        }

        var result = new List<ChangeGroupViewModel>(buckets.Count);
        foreach (var bucket in buckets)
        {
            var items = bucket.Entries.Select(e => CreateItemViewModel(e, showElementLabel: false, conflicts)).ToList();
            result.Add(new ChangeGroupViewModel(
                bucket.Key,
                bucket.Title,
                bucket.Subtitle,
                bucket.SourceLocation,
                bucket.IsUsingAncestorSource,
                bucket.AncestorDescription,
                bucket.RootTarget,
                items,
                isExpanded: !_collapsedGroupKeys.Contains(bucket.Key),
                _session.ChangeLedger,
                _session.ChangeExportService,
                _session.SourceNavigationService,
                CopyTextWithFeedback,
                OnGroupFocused,
                target => _navigateToElement(target, null),
                OnGroupExpandedChanged,
                OnItemSelectionChanged));
        }

        return result;
    }

    private List<ChangeGroupViewModel> BuildFileGroups(
        List<ChangeEntry> entries,
        IReadOnlyDictionary<Guid, ChangeConflictGroup> conflicts)
    {
        var buckets = new List<GroupBucket>();
        var map = new Dictionary<string, GroupBucket>(StringComparer.Ordinal);

        foreach (var entry in entries)
        {
            var loc = entry.EffectiveSourceLocation;
            var key = loc is not null
                ? $"file:{loc.FilePath ?? loc.SourceUri?.ToString() ?? loc.FileName}"
                : "file:none";

            if (!map.TryGetValue(key, out var bucket))
            {
                var title = loc is not null ? loc.FileName : "No XAML source";
                var customLink = loc is not null ? loc.FilePath ?? loc.SourceUri?.ToString() : null;
                var groupLoc = loc is not null ? loc with { LineNumber = 0, LinePosition = 0 } : null;
                bucket = new GroupBucket(key, title, null, groupLoc, IsUsingAncestorSource: false, null, null, [], customLink);
                map[key] = bucket;
                buckets.Add(bucket);
            }

            bucket.Entries.Add(entry);
        }

        var result = new List<ChangeGroupViewModel>(buckets.Count);
        foreach (var bucket in buckets)
        {
            var items = bucket.Entries.Select(e => CreateItemViewModel(e, showElementLabel: true, conflicts)).ToList();
            result.Add(new ChangeGroupViewModel(
                bucket.Key,
                bucket.Title,
                bucket.Subtitle,
                bucket.SourceLocation,
                bucket.IsUsingAncestorSource,
                bucket.AncestorDescription,
                rootTarget: null,
                items,
                isExpanded: !_collapsedGroupKeys.Contains(bucket.Key),
                _session.ChangeLedger,
                _session.ChangeExportService,
                _session.SourceNavigationService,
                CopyTextWithFeedback,
                OnGroupFocused,
                target => _navigateToElement(target, null),
                OnGroupExpandedChanged,
                OnItemSelectionChanged,
                bucket.CustomSourceLinkText));
        }

        return result;
    }

    private ChangeItemViewModel CreateItemViewModel(
        ChangeEntry entry,
        bool showElementLabel,
        IReadOnlyDictionary<Guid, ChangeConflictGroup> conflicts)
    {
        conflicts.TryGetValue(entry.Id, out var conflictGroup);
        var markupPeek = _session.ChangeExportService.PeekSourceAttribute(entry);
        return new ChangeItemViewModel(
            entry,
            showElementLabel,
            conflictGroup,
            markupPeek,
            _session.ChangeLedger,
            _session.ChangeExportService,
            CopyTextWithFeedback,
            OnItemFocused,
            OnItemSelectionChanged,
            _navigateToElement);
    }

    private void RevertAllWithUndo()
    {
        var revertedCount = _session.ChangeLedger.RevertAll(out var undoAction);
        if (revertedCount <= 0)
        {
            return;
        }

        _session.ToastService.Show(
            $"Reverted {revertedCount} live {(revertedCount == 1 ? "change" : "changes")}.",
            DevToolsToastSeverity.Info,
            TimeSpan.FromSeconds(5),
            actionLabel: undoAction is not null ? "Undo" : null,
            action: undoAction);
    }

    private bool MatchesVisibilityOptions(ChangeEntry entry, IReadOnlyDictionary<Guid, ChangeConflictGroup> conflicts)
    {
        if (!_showPending && entry.IsPending)
        {
            return false;
        }

        if (!_showDone && entry.IsApplied)
        {
            return false;
        }

        if (!_showConflicts && conflicts.ContainsKey(entry.Id))
        {
            return false;
        }

        if (!_showUnloaded && !entry.IsTargetAlive)
        {
            return false;
        }

        return true;
    }

    private bool MatchesFilter(ChangeEntry entry)
    {
        if (!Filter.HasActiveFilter)
        {
            return true;
        }

        return Filter.Matches(entry.RootElementDescription) ||
               Filter.Matches(entry.PropertyName) ||
               Filter.Matches(entry.PropertyPath) ||
               Filter.Matches(entry.OldValueSummary) ||
               Filter.Matches(entry.NewValueSummary) ||
               Filter.Matches(entry.EffectiveSourceLocation?.DisplayText);
    }

    private void RestoreOrPickFocusedItem()
    {
        ChangeItemViewModel? restored = null;
        ChangeItemViewModel? firstWithLocalSource = null;
        ChangeItemViewModel? firstItem = null;

        foreach (var group in Groups)
        {
            foreach (var item in group.Items)
            {
                firstItem ??= item;
                if (firstWithLocalSource is null && item.Entry.EffectiveSourceLocation is { IsLocalFile: true })
                {
                    firstWithLocalSource = item;
                }

                if (_focusedEntryId is { } id && item.Entry.Id == id)
                {
                    restored = item;
                }
            }
        }

        FocusedItem = restored ?? firstWithLocalSource ?? firstItem;
    }

    private void RefreshExportPreviews()
    {
        _hasPendingPromptNoteRefresh = false;
        var selectedEntries = _session.ChangeLedger.Entries
            .Where(static e => e.IsSelectedForExport)
            .ToList();

        SelectedExportCount = selectedEntries.Count;
        SummaryText = BuildSummaryText();

        if (selectedEntries.Count == 0)
        {
            _lastAiExportResult = null;
            AiPromptText = string.Empty;
            XamlSnippetsText = string.Empty;
            AiBudgetSummaryText = string.Empty;
            IsAiPreviewTruncated = false;
        }
        else
        {
            var options = new ChangePromptOptions(
                UserNote: _promptUserNote,
                IncludeTreePath: _includeTreePath,
                IncludeSourceSnippet: _includeSourceSnippet,
                IncludeOriginDetails: _includeOriginDetails);
            var result = _session.AiExportService.ExportChangesPrompt(selectedEntries, options);
            _lastAiExportResult = result;
            AiPromptText = result.Markdown;
            XamlSnippetsText = _session.ChangeExportService.ExportXamlSnippets(selectedEntries);
            IsAiPreviewTruncated = result.WasTruncated;
            var parts = new List<string>(3)
            {
                $"~{Humanizer.HumanizeNumber(result.EstimatedTokens)} / {Humanizer.HumanizeNumber(result.BudgetTokens)} tok",
            };
            if (result.WasTruncated)
            {
                parts.Add(result.OmittedItemCount > 0 ? $"{Humanizer.HumanizeNumber(result.OmittedItemCount)} omitted" : "trimmed");
            }

            if (result.RedactedCount > 0)
            {
                parts.Add($"{result.RedactedCount.ToString(CultureInfo.InvariantCulture)} redacted");
            }

            AiBudgetSummaryText = string.Join(" · ", parts);
        }

        CopyAiPromptCommand.RaiseCanExecuteChanged();
        CopyXamlCommand.RaiseCanExecuteChanged();
        CopyActivePreviewCommand.RaiseCanExecuteChanged();
    }

    private void RefreshSourcePreview()
    {
        if (_focusedItem is not { } item)
        {
            ActiveSourceLocation = null;
            SourceLines = [];
            HasSourceLines = false;
            SourceHeaderText = "No selection";
            SourceTreePathText = null;
            RaisePropertyChanged(nameof(HasSourceTreePath));
            SourceEmptyMessage = "Select a change to preview its source context.";
            CanOpenActiveSource = false;
            ActiveSourceToolTip = null;
            RaiseActiveSourceCommands();
            return;
        }

        var entry = item.Entry;
        var location = entry.EffectiveSourceLocation;
        ActiveSourceLocation = location;
        SourceTreePathText = string.IsNullOrEmpty(entry.Context.ElementTreePath) ? null : entry.Context.ElementTreePath;
        RaisePropertyChanged(nameof(HasSourceTreePath));

        if (location is null)
        {
            SourceLines = [];
            HasSourceLines = false;
            SourceHeaderText = $"{entry.RootElementDescription} (no XAML source)";
            SourceEmptyMessage = "No XAML source location was recorded for this element or its ancestors (likely created purely in C#).";
            CanOpenActiveSource = false;
            ActiveSourceToolTip = null;
            RaiseActiveSourceCommands();
            return;
        }

        SourceHeaderText = entry.IsUsingAncestorSource
            ? $"{location.DisplayText} (via {entry.Context.NearestAncestorDescription})"
            : location.DisplayText;
        CanOpenActiveSource = _session.SourceNavigationService.CanOpen(location);
        ActiveSourceToolTip = CanOpenActiveSource
            ? _session.SourceNavigationService.GetOpenActionLabel(location)
            : location.FilePath ?? location.DisplayText;

        var snippet = _session.SourceSnippetReader.ReadSnippet(location, contextLines: 10);
        if (snippet is { Lines.Count: > 0 })
        {
            SourceLines = snippet.Lines;
            HasSourceLines = true;
            SourceEmptyMessage = string.Empty;
        }
        else
        {
            SourceLines = [];
            HasSourceLines = false;
            SourceEmptyMessage = location.IsLocalFile
                ? "Unable to read the source lines for this file."
                : $"Source is not a local file on disk ({location.SourceUri?.ToString() ?? location.DisplayText}).";
        }

        RaiseActiveSourceCommands();
    }

    private string BuildSummaryText()
    {
        if (TotalCount == 0)
        {
            return string.Empty;
        }

        var parts = new List<string>();
        if (SelectedExportCount != PendingCount)
        {
            parts.Add($"{SelectedExportCount}/{TotalCount} selected");
        }

        if (PendingCount > 0)
        {
            parts.Add($"{PendingCount} pending");
        }

        if (DoneCount > 0)
        {
            parts.Add($"{DoneCount} done");
        }

        if (ConflictCount > 0)
        {
            parts.Add($"{ConflictCount} conflict{(ConflictCount == 1 ? string.Empty : "s")}");
        }

        return string.Join(", ", parts);
    }

    private void OnItemFocused(ChangeItemViewModel item)
    {
        FocusedItem = item;
    }

    private void OnGroupFocused(ChangeGroupViewModel group)
    {
        if (group.Items.Count > 0)
        {
            FocusedItem = group.Items[0];
        }
    }

    private void OnGroupExpandedChanged(string key, bool isExpanded)
    {
        if (isExpanded)
        {
            _collapsedGroupKeys.Remove(key);
        }
        else
        {
            _collapsedGroupKeys.Add(key);
        }
    }

    private void OnItemSelectionChanged()
    {
        foreach (var group in Groups)
        {
            group.SyncGroupSelection();
        }

        RefreshExportPreviews();
    }

    private void SetAllVisibleSelected(bool isSelected)
    {
        foreach (var group in Groups)
        {
            foreach (var item in group.Items)
            {
                item.SetSelectedForExportSilently(isSelected);
            }

            group.SyncGroupSelection();
        }

        RefreshExportPreviews();
    }

    private void CopyAiPrompt()
    {
        FlushPendingPreviewRefresh();
        if (_lastAiExportResult is not { } result || string.IsNullOrEmpty(result.Markdown))
        {
            return;
        }

        AiCopyFeedback.CopyAiResultAsync(_clipboardProvider(), result, "Failed to copy AI prompt.")
            .Detach("Failed to copy AI prompt.");
    }

    private void CopyXaml()
    {
        if (!string.IsNullOrEmpty(XamlSnippetsText))
        {
            XamlCopyFeedback.CopyAsync(_clipboardProvider(), XamlSnippetsText, "Failed to copy XAML snippets.")
                .Detach("Failed to copy XAML snippets.");
        }
    }

    private void CopyActivePreview()
    {
        switch (_previewTab)
        {
            case ChangesPreviewTab.AiPrompt:
                CopyAiPrompt();
                break;
            case ChangesPreviewTab.Xaml:
                CopyXaml();
                break;
            default:
                CopyActiveSourcePath();
                break;
        }
    }

    private string GetActivePreviewText()
    {
        return _previewTab switch
        {
            ChangesPreviewTab.AiPrompt => AiPromptText,
            ChangesPreviewTab.Xaml => XamlSnippetsText,
            ChangesPreviewTab.Source => ActiveSourceLocation is { } loc
                ? !string.IsNullOrEmpty(loc.FilePath) ? loc.LineNumber > 0 ? $"{loc.FilePath}:{loc.LineNumber}" : loc.FilePath : loc.DisplayText
                : string.Empty,
            _ => string.Empty,
        };
    }

    private void OpenActiveSource()
    {
        if (ActiveSourceLocation is not null)
        {
            _session.SourceNavigationService.Open(ActiveSourceLocation);
        }
    }

    private void CopyActiveSourcePath()
    {
        if (ActiveSourceLocation is not { } location)
        {
            return;
        }

        var text = !string.IsNullOrEmpty(location.FilePath)
            ? location.LineNumber > 0 ? $"{location.FilePath}:{location.LineNumber}" : location.FilePath
            : location.DisplayText;
        CopyTextWithFeedback(text, "Copied path");
    }

    private void CopyTextWithFeedback(string text, string feedbackLabel)
    {
        XamlCopyFeedback.TriggerCustom(feedbackLabel);
        CopyTextWithFeedbackAsync(text).Detach("Failed to copy changes output to clipboard.");
    }

    private async Task CopyTextWithFeedbackAsync(string text)
    {
        if (string.IsNullOrEmpty(text) || _clipboardProvider() is not { } clipboard)
        {
            return;
        }

        await clipboard.SetTextAsync(text);
    }

    private void OnSettingsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (IsDisposed)
        {
            return;
        }

        if (e.PropertyName is nameof(DevToolsSettingsService.AiExportPreset)
            or nameof(DevToolsSettingsService.AiExportRedactionMode)
            or nameof(DevToolsSettingsService.AiExportIncludeSourceContext))
        {
            RefreshExportPreviews();
        }
    }

    private void RaiseCommandStates()
    {
        SelectAllCommand.RaiseCanExecuteChanged();
        SelectNoneCommand.RaiseCanExecuteChanged();
        ClearDoneCommand.RaiseCanExecuteChanged();
        PruneUnloadedCommand.RaiseCanExecuteChanged();
        RevertAllCommand.RaiseCanExecuteChanged();
    }

    private void RaiseActiveSourceCommands()
    {
        OpenActiveSourceCommand.RaiseCanExecuteChanged();
        CopyActiveSourcePathCommand.RaiseCanExecuteChanged();
        CopyActivePreviewCommand.RaiseCanExecuteChanged();
    }

    private void OnLedgerEntriesChanged(object? sender, EventArgs e)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            HandleLedgerEntriesChanged();
        }
        else
        {
            Dispatcher.UIThread.Post(HandleLedgerEntriesChanged);
        }
    }

    private void HandleLedgerEntriesChanged()
    {
        if (IsDisposed)
        {
            return;
        }

        if (!IsViewActive)
        {
            _isRefreshPending = true;
            return;
        }

        _isRefreshPending = false;
        RefreshFromLedger();
    }

    private void OnFilterChanged(object? sender, EventArgs e)
    {
        RefreshFromLedger();
    }

    private sealed record GroupBucket(
        string Key,
        string Title,
        string? Subtitle,
        SourceLocation? SourceLocation,
        bool IsUsingAncestorSource,
        string? AncestorDescription,
        object? RootTarget,
        List<ChangeEntry> Entries,
        string? CustomSourceLinkText = null);
}
