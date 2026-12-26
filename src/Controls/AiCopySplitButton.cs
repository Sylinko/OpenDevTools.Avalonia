using Avalonia.Controls.Primitives;
using OpenDevTools.Avalonia.Services;
using HAlign = Avalonia.Layout.HorizontalAlignment;
using VAlign = Avalonia.Layout.VerticalAlignment;

namespace OpenDevTools.Avalonia.Controls;

internal sealed record AiCopyMenuAction(
    string Header,
    DevIconKind IconKind,
    Action Execute,
    Func<bool>? CanExecute = null,
    bool IsSeparatorBefore = false,
    string? Hint = null);

/// <summary>
/// Compact joined split-button for AI-oriented copy and file-export actions with a structured
/// popover Flyout matching the rest of OpenDevTools (action rows + SegmentedControl options).
/// </summary>
internal sealed class AiCopySplitButton : TemplatedControl
{
    public static readonly StyledProperty<CopyFeedbackState?> FeedbackProperty =
        AvaloniaProperty.Register<AiCopySplitButton, CopyFeedbackState?>(nameof(Feedback));

    public static readonly StyledProperty<ICommand?> PrimaryCommandProperty =
        AvaloniaProperty.Register<AiCopySplitButton, ICommand?>(nameof(PrimaryCommand));

    public static readonly StyledProperty<object?> DefaultToolTipProperty =
        AvaloniaProperty.Register<AiCopySplitButton, object?>(nameof(DefaultToolTip));

    public static readonly StyledProperty<string?> DropdownToolTipProperty =
        AvaloniaProperty.Register<AiCopySplitButton, string?>(nameof(DropdownToolTip), "Export options");

    public static readonly StyledProperty<bool> ShowBudgetSelectorProperty =
        AvaloniaProperty.Register<AiCopySplitButton, bool>(nameof(ShowBudgetSelector), true);

    public static readonly StyledProperty<IReadOnlyList<AiCopyMenuAction>?> ActionsProperty =
        AvaloniaProperty.Register<AiCopySplitButton, IReadOnlyList<AiCopyMenuAction>?>(nameof(Actions));

    public static readonly StyledProperty<DevToolsSettingsService?> SettingsProperty =
        AvaloniaProperty.Register<AiCopySplitButton, DevToolsSettingsService?>(nameof(Settings));

    private Button? _primaryButton;
    private Button? _dropdownButton;
    private CopyFeedbackState? _subscribedFeedback;

    internal WeakReference<Flyout>? LastOpenedFlyoutForTest { get; private set; }

    static AiCopySplitButton()
    {
        FeedbackProperty.Changed.AddClassHandler<AiCopySplitButton>((control, _) => control.SyncFeedbackSubscription());
        DefaultToolTipProperty.Changed.AddClassHandler<AiCopySplitButton>((control, _) => control.SyncToolTip());
    }

    public CopyFeedbackState? Feedback
    {
        get => GetValue(FeedbackProperty);
        set => SetValue(FeedbackProperty, value);
    }

    public ICommand? PrimaryCommand
    {
        get => GetValue(PrimaryCommandProperty);
        set => SetValue(PrimaryCommandProperty, value);
    }

    public object? DefaultToolTip
    {
        get => GetValue(DefaultToolTipProperty);
        set => SetValue(DefaultToolTipProperty, value);
    }

    public string? DropdownToolTip
    {
        get => GetValue(DropdownToolTipProperty);
        set => SetValue(DropdownToolTipProperty, value);
    }

    public bool ShowBudgetSelector
    {
        get => GetValue(ShowBudgetSelectorProperty);
        set => SetValue(ShowBudgetSelectorProperty, value);
    }

    public IReadOnlyList<AiCopyMenuAction>? Actions
    {
        get => GetValue(ActionsProperty);
        set => SetValue(ActionsProperty, value);
    }

    public DevToolsSettingsService? Settings
    {
        get => GetValue(SettingsProperty);
        set => SetValue(SettingsProperty, value);
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);

        if (_dropdownButton is not null)
        {
            _dropdownButton.Click -= OnDropdownClick;
        }

        _primaryButton = e.NameScope.Find<Button>("PART_PrimaryButton");
        _dropdownButton = e.NameScope.Find<Button>("PART_DropdownButton");

        if (_dropdownButton is not null)
        {
            _dropdownButton.Click += OnDropdownClick;
        }

        SyncFeedbackSubscription();
        SyncToolTip();
        SyncStateClasses();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_subscribedFeedback is not null)
        {
            _subscribedFeedback.PropertyChanged -= OnFeedbackPropertyChanged;
            _subscribedFeedback = null;
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        SyncFeedbackSubscription();
    }

    private void SyncFeedbackSubscription()
    {
        if (ReferenceEquals(_subscribedFeedback, Feedback))
        {
            return;
        }

        if (_subscribedFeedback is not null)
        {
            _subscribedFeedback.PropertyChanged -= OnFeedbackPropertyChanged;
        }

        _subscribedFeedback = Feedback;
        if (_subscribedFeedback is not null)
        {
            _subscribedFeedback.PropertyChanged += OnFeedbackPropertyChanged;
        }

        SyncToolTip();
        SyncStateClasses();
    }

    private void OnFeedbackPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(CopyFeedbackState.FeedbackToolTip) or nameof(CopyFeedbackState.IsCopied))
        {
            SyncToolTip();
        }

        if (e.PropertyName is nameof(CopyFeedbackState.IsCopied) or nameof(CopyFeedbackState.IsWarning))
        {
            SyncStateClasses();
        }
    }

    private void SyncToolTip()
    {
        var tip = Feedback?.FeedbackToolTip ?? DefaultToolTip;
        if (_primaryButton is not null)
        {
            ToolTip.SetTip(_primaryButton, tip);
        }
    }

    private void SyncStateClasses()
    {
        var copied = Feedback?.IsCopied is true;
        var warning = Feedback?.IsWarning is true;
        Classes.Set("done-active", copied && !warning);
        Classes.Set("warn-active", copied && warning);
    }

    private void OnDropdownClick(object? sender, RoutedEventArgs e)
    {
        if (_dropdownButton is null)
        {
            return;
        }

        var actions = Actions;
        var settings = Settings;
        var hasActions = actions is { Count: > 0 };
        if (!hasActions && settings is null)
        {
            return;
        }

        var root = new StackPanel { Width = 260, Spacing = 8 };
        var flyout = new Flyout
        {
            Placement = PlacementMode.BottomEdgeAlignedRight,
            Content = root,
        };

        var cleanupActions = new List<Action>();

        if (hasActions && actions is not null)
        {
            var actionList = new StackPanel { Spacing = 2 };
            foreach (var action in actions)
            {
                if (action.IsSeparatorBefore && actionList.Children.Count > 0)
                {
                    actionList.Children.Add(CreateDivider(new Thickness(0, 2), cleanupActions));
                }

                var rowGrid = new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
                    ColumnSpacing = 8,
                };

                var icon = new DevIcon
                {
                    Kind = action.IconKind,
                    Size = 13,
                    VerticalAlignment = VAlign.Center,
                };
                var iconForegroundSub = icon.Bind(DevIcon.ForegroundProperty, this.GetResourceObservable("DevMutedTextBrush"));
                cleanupActions.Add(iconForegroundSub.Dispose);
                Grid.SetColumn(icon, 0);
                rowGrid.Children.Add(icon);

                var header = new TextBlock
                {
                    Text = action.Header,
                    VerticalAlignment = VAlign.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                };
                Grid.SetColumn(header, 1);
                rowGrid.Children.Add(header);

                if (!string.IsNullOrEmpty(action.Hint))
                {
                    var hint = new TextBlock
                    {
                        Text = action.Hint,
                        FontSize = 10,
                        VerticalAlignment = VAlign.Center,
                    };
                    var hintForegroundSub = hint.Bind(TextBlock.ForegroundProperty, this.GetResourceObservable("DevMutedTextBrush"));
                    cleanupActions.Add(hintForegroundSub.Dispose);
                    Grid.SetColumn(hint, 2);
                    rowGrid.Children.Add(hint);
                }

                var button = new Button
                {
                    Classes = { "dev-flyout-action" },
                    Content = rowGrid,
                    IsEnabled = action.CanExecute?.Invoke() ?? true,
                };
                var capturedAction = action;
                EventHandler<RoutedEventArgs> onClick = (_, _) =>
                {
                    flyout.Hide();
                    capturedAction.Execute();
                };
                button.Click += onClick;
                cleanupActions.Add(() => button.Click -= onClick);
                actionList.Children.Add(button);
            }

            root.Children.Add(actionList);
        }

        if (settings is not null)
        {
            if (hasActions)
            {
                root.Children.Add(CreateDivider(new Thickness(0), cleanupActions));
            }

            if (ShowBudgetSelector)
            {
                var budgetGroup = new StackPanel { Spacing = 4 };
                budgetGroup.Children.Add(new TextBlock { Classes = { "dev-label" }, Text = "Budget" });

                var budgetSegment = new SegmentedControl
                {
                    Classes = { "stretch" },
                    Items =
                    {
                        CreateSegmentItem("Compact", AiExportPreset.Compact, "~1.5K tokens (6,000 chars)"),
                        CreateSegmentItem("Standard", AiExportPreset.Standard, "~4K tokens (16,000 chars)"),
                        CreateSegmentItem("Deep", AiExportPreset.Deep, "~12K tokens (48,000 chars)"),
                        CreateSegmentItem("Full", AiExportPreset.Full, "~30K tokens (120,000 chars)"),
                    },
                    SelectedOption = settings.AiExportPreset,
                };

                EventHandler<AvaloniaPropertyChangedEventArgs> onBudgetChanged = (_, args) =>
                {
                    if (args.Property == SegmentedControl.SelectedOptionProperty && args.NewValue is AiExportPreset preset)
                    {
                        settings.AiExportPreset = preset;
                    }
                };
                budgetSegment.PropertyChanged += onBudgetChanged;
                cleanupActions.Add(() => budgetSegment.PropertyChanged -= onBudgetChanged);

                budgetGroup.Children.Add(budgetSegment);
                root.Children.Add(budgetGroup);
            }

            var redactionGroup = new StackPanel { Spacing = 4 };
            redactionGroup.Children.Add(new TextBlock { Classes = { "dev-label" }, Text = "Redaction" });

            var redactionSegment = new SegmentedControl
            {
                Classes = { "stretch" },
                Items =
                {
                    CreateSegmentItem("Secrets", AiRedactionMode.Secrets, "Passwords, tokens, keys, connection strings, and auth URLs"),
                    CreateSegmentItem("Strict", AiRedactionMode.Strict, "Also redact PII and replace user text with length placeholders"),
                    CreateSegmentItem("Off", AiRedactionMode.Off, "Disable automatic redaction"),
                },
                SelectedOption = settings.AiExportRedactionMode,
            };

            EventHandler<AvaloniaPropertyChangedEventArgs> onRedactionChanged = (_, args) =>
            {
                if (args.Property == SegmentedControl.SelectedOptionProperty && args.NewValue is AiRedactionMode mode)
                {
                    settings.AiExportRedactionMode = mode;
                }
            };
            redactionSegment.PropertyChanged += onRedactionChanged;
            cleanupActions.Add(() => redactionSegment.PropertyChanged -= onRedactionChanged);

            redactionGroup.Children.Add(redactionSegment);
            root.Children.Add(redactionGroup);
        }

        EventHandler? onClosed = null;
        onClosed = (_, _) =>
        {
            flyout.Closed -= onClosed;
            foreach (var cleanup in cleanupActions)
            {
                cleanup();
            }
        };
        flyout.Closed += onClosed;

        LastOpenedFlyoutForTest = new WeakReference<Flyout>(flyout);
        flyout.ShowAt(_dropdownButton);
    }

    private Border CreateDivider(Thickness margin, List<Action> cleanupActions)
    {
        var divider = new Border { Height = 1, Margin = margin };
        var backgroundSub = divider.Bind(Border.BackgroundProperty, this.GetResourceObservable("DevBorderBrush"));
        cleanupActions.Add(backgroundSub.Dispose);
        return divider;
    }

    private static SegmentedControlItem CreateSegmentItem(string label, object value, string toolTip)
    {
        var item = new SegmentedControlItem
        {
            Content = new TextBlock { Text = label, HorizontalAlignment = HAlign.Center },
            Value = value,
        };
        ToolTip.SetTip(item, toolTip);
        return item;
    }
}
