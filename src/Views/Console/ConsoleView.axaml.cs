using Avalonia.Controls.Primitives;
using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Internals;

namespace OpenDevTools.Avalonia.Views.Console;

internal partial class ConsoleView : DevUserControl<ConsoleViewModel>
{
    public ConsoleView()
    {
        InitializeComponent();
        ConsoleList.ContainerPrepared += OnConsoleListContainerPrepared;
        ConsoleList.ContainerClearing += OnConsoleListContainerClearing;

        foreach (var toggle in new[]
                 {
                     PART_LevelVerbose,
                     PART_LevelDebug,
                     PART_LevelInformation,
                     PART_LevelWarning,
                     PART_LevelError,
                     PART_LevelFatal,
                 })
        {
            toggle.AddHandler(PointerPressedEvent, OnLevelTogglePointerPressed, RoutingStrategies.Tunnel);
        }
    }

    public void OpenAndFocusFind()
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        vm.IsFindBarOpen = true;
        Dispatcher.UIThread.Post(
            () =>
            {
                PART_FindTextBox.Focus();
                PART_FindTextBox.SelectAll();
            },
            DispatcherPriority.Input);
    }

    protected override void OnViewModelAttached(ConsoleViewModel viewModel, CompositeDisposable subscriptions)
    {
        base.OnViewModelAttached(viewModel, subscriptions);
        viewModel.ScrollToRowRequested += OnScrollToRowRequested;
        subscriptions.Add(Disposable.Create(() => viewModel.ScrollToRowRequested -= OnScrollToRowRequested));
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        if (e.Handled || ViewModel is not { } vm)
        {
            return;
        }

        if (e.Key == Key.Escape && vm.IsFindBarOpen)
        {
            vm.IsFindBarOpen = false;
            ConsoleList.Focus();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.L && e.KeyModifiers.HasFlag(KeyModifiers.Control) && !IsTextInputFocused(e.Source))
        {
            vm.ClearCommand.Execute(null);
            e.Handled = true;
        }
    }

    private static void OnConsoleListContainerPrepared(object? sender, ContainerPreparedEventArgs e)
    {
        AvaloniaInternals.MarkDevToolsSubtree(e.Container);
    }

    private static void OnConsoleListContainerClearing(object? sender, ContainerClearingEventArgs e)
    {
        AvaloniaInternals.MarkDevToolsSubtree(e.Container);
    }

    private void OnScrollToRowRequested(object? sender, ConsoleLogRowViewModel row)
    {
        ListBoxAssist.ScrollIntoView(ConsoleList, row);
    }

    private void OnLevelTogglePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not ToggleButton { Tag: string levelTag } ||
            ViewModel is not { } vm ||
            !e.KeyModifiers.HasFlag(KeyModifiers.Alt) ||
            !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (Enum.TryParse<DevToolsLogLevel>(levelTag, ignoreCase: true, out var level))
        {
            vm.SoloLevel(level);
            e.Handled = true;
        }
    }

    private void OnRowHeaderPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Border { DataContext: ConsoleLogRowViewModel row } border ||
            !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (IsInsideInteractiveChild(e.Source as Visual, border))
        {
            return;
        }

        var expanding = !row.IsExpanded;
        if (expanding && ViewModel is { IsAutoScrollEnabled: true } autoScrollVm)
        {
            autoScrollVm.IsAutoScrollEnabled = false;
        }

        row.IsExpanded = expanding;
        if (ViewModel is { } vm)
        {
            vm.SelectedRow = row;
        }

        e.Handled = true;
    }

    private void OnRowContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not Border { DataContext: ConsoleLogRowViewModel row } border || ViewModel is not { } vm)
        {
            return;
        }

        vm.SelectedRow = row;
        var flyout = new MenuFlyout();
        flyout.Items.Add(
            CreateItem(
                row.IsExpanded ? "Collapse" : "Expand",
                row.IsExpanded ? DevIconKind.ChevronUp : DevIconKind.ChevronDown,
                () => row.IsExpanded = !row.IsExpanded));
        flyout.Items.Add(new Separator());
        flyout.Items.Add(CreateItem("Copy Message", DevIconKind.Copy, () => row.CopyMessageCommand.Execute(null)));
        flyout.Items.Add(CreateItem("Copy Entry", DevIconKind.Copy, () => row.CopyTextCommand.Execute(null)));
        flyout.Items.Add(CreateItem("Copy as JSON", DevIconKind.Braces, () => row.CopyJsonCommand.Execute(null)));
        flyout.Items.Add(CreateItem("Copy Timestamp (ISO)", DevIconKind.Copy, () => row.CopyTimestampCommand.Execute(null)));
        if (row.HasVisualSource)
        {
            flyout.Items.Add(new Separator());
            flyout.Items.Add(CreateItem("Locate Element", DevIconKind.Target, () => row.LocateElementCommand.Execute(null)));
        }

        flyout.Items.Add(new Separator());
        flyout.Items.Add(CreateItem($"Filter level: {row.Level}", DevIconKind.Filter, () => row.FilterLevelCommand.Execute(null)));
        flyout.Items.Add(CreateItem($"Exclude level: {row.Level}", DevIconKind.Ban, () => row.ExcludeLevelCommand.Execute(null)));
        flyout.Items.Add(CreateItem($"Filter source: {row.Record.Source}", DevIconKind.Filter, () => row.FilterSourceCommand.Execute(null)));
        flyout.Items.Add(CreateItem($"Exclude source: {row.Record.Source}", DevIconKind.Ban, () => row.ExcludeSourceCommand.Execute(null)));
        if (row is { HasCategory: true, Record.Category: { } category })
        {
            flyout.Items.Add(CreateItem($"Filter category: {category}", DevIconKind.Filter, () => row.FilterCategoryCommand.Execute(null)));
            flyout.Items.Add(CreateItem($"Exclude category: {category}", DevIconKind.Ban, () => row.ExcludeCategoryCommand.Execute(null)));
        }

        flyout.ShowAt(border, showAtPointer: true);
        e.Handled = true;
    }

    private void OnPropertyRowContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not Border { DataContext: ConsolePropertyItemViewModel prop } border)
        {
            return;
        }

        var flyout = new MenuFlyout();
        flyout.Items.Add(CreateItem($"Filter {prop.Key}={prop.ValueDisplay}", DevIconKind.Filter, () => prop.FilterCommand.Execute(null)));
        flyout.Items.Add(CreateItem($"Exclude {prop.Key}={prop.ValueDisplay}", DevIconKind.Ban, () => prop.ExcludeCommand.Execute(null)));
        flyout.Items.Add(new Separator());
        flyout.Items.Add(CreateItem("Copy Value", DevIconKind.Copy, () => prop.CopyValueCommand.Execute(null)));
        flyout.ShowAt(border, showAtPointer: true);
        e.Handled = true;
    }

    private void OnFindTextBoxKeyDown(object? sender, KeyEventArgs e)
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        if (e.Key == Key.Enter)
        {
            if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
            {
                vm.FindPreviousCommand.Execute(null);
            }
            else
            {
                vm.FindNextCommand.Execute(null);
            }

            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            vm.IsFindBarOpen = false;
            ConsoleList.Focus();
            e.Handled = true;
        }
    }

    private void OnConsoleListKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled || IsTextInputFocused(e.Source) || ViewModel is not { } vm)
        {
            return;
        }

        if (e.Key == Key.L && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            vm.ClearCommand.Execute(null);
            e.Handled = true;
            return;
        }

        if (vm.SelectedRow is not { } row)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Enter:
            case Key.Space:
                var expanding = !row.IsExpanded;
                if (expanding && vm.IsAutoScrollEnabled)
                {
                    vm.IsAutoScrollEnabled = false;
                }

                row.IsExpanded = expanding;
                e.Handled = true;
                break;
            case Key.Right:
                if (!row.IsExpanded)
                {
                    if (vm.IsAutoScrollEnabled)
                    {
                        vm.IsAutoScrollEnabled = false;
                    }

                    row.IsExpanded = true;
                    e.Handled = true;
                }

                break;
            case Key.Left:
                if (row.IsExpanded)
                {
                    row.IsExpanded = false;
                    e.Handled = true;
                }

                break;
            case Key.C when e.KeyModifiers.HasFlag(KeyModifiers.Control):
                row.CopyTextCommand.Execute(null);
                e.Handled = true;
                break;
        }
    }

    private static bool IsInsideInteractiveChild(Visual? source, Visual? boundary)
    {
        var current = source;
        while (current is not null && !ReferenceEquals(current, boundary))
        {
            if (current is Button or ToggleButton or TextBox)
            {
                return true;
            }

            current = current.GetVisualParent();
        }

        return false;
    }

    private static bool IsTextInputFocused(object? source) => source is TextBox;

    private static MenuItem CreateItem(string header, DevIconKind iconKind, Action action) =>
        new()
        {
            Header = header,
            Icon = new DevIcon { Kind = iconKind, Size = 12 },
            Command = new RelayCommand(action),
        };
}
