using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenDevTools.Avalonia.Common;
using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Controls.DetachableInspector;
using OpenDevTools.Avalonia.Inspection.Styles;
using OpenDevTools.Avalonia.Services;
using OpenDevTools.Avalonia.Views;
using OpenDevTools.Avalonia.Views.Console;
using OpenDevTools.Avalonia.Views.Elements;
using OpenDevTools.Avalonia.Views.Elements.Properties;

namespace OpenDevTools.Avalonia.Tests.Controls;

[TestFixture]
public class UiControlsHardeningTests
{
    [Test]
    public void DetachableInspectorWindow_EscapeWithOpenNestedDropdown_DoesNotCloseWindow()
    {
        AvaloniaTestFixture.RunWithSession(session =>
        {
            var autoComplete = new AutoCompleteBox
            {
                ItemsSource = new[] { "Alpha", "Beta" },
                MinimumPrefixLength = 0,
                Text = "A",
            };
            var combo = new ComboBox
            {
                ItemsSource = new[] { "One", "Two" },
                SelectedIndex = 0,
            };
            var content = new StackPanel
            {
                Children = { autoComplete, combo },
            };

            var host = DetachableInspectorHost.Show(
                session,
                new DetachableInspectorDescriptor
                {
                    Title = "Editor",
                    Content = content,
                    DefaultWidth = 280,
                });

            try
            {
                var window = host.Window;
                Assert.That(window, Is.Not.Null);
                if (window is null)
                {
                    return;
                }

                Flush(window);

                var innerTextBox = autoComplete.GetVisualDescendants().OfType<TextBox>().FirstOrDefault();
                Assert.That(innerTextBox, Is.Not.Null);

                autoComplete.IsDropDownOpen = true;
                var escFromAutoCompleteChild = new KeyEventArgs
                {
                    RoutedEvent = InputElement.KeyDownEvent,
                    Key = Key.Escape,
                    Source = innerTextBox,
                };
                innerTextBox?.RaiseEvent(escFromAutoCompleteChild);
                Flush(window);
                Assert.That(host.IsClosed, Is.False);

                combo.IsDropDownOpen = true;
                var comboChild = combo.GetVisualDescendants().OfType<Interactive>().FirstOrDefault() ?? (Interactive)combo;
                var escFromComboChild = new KeyEventArgs
                {
                    RoutedEvent = InputElement.KeyDownEvent,
                    Key = Key.Escape,
                    Source = comboChild,
                };
                comboChild.RaiseEvent(escFromComboChild);
                Flush(window);
                Assert.That(host.IsClosed, Is.False);

                // Once dropdowns are closed, Escape closes the floating inspector window.
                autoComplete.IsDropDownOpen = false;
                combo.IsDropDownOpen = false;
                var escToClose = new KeyEventArgs
                {
                    RoutedEvent = InputElement.KeyDownEvent,
                    Key = Key.Escape,
                    Source = content,
                };
                content.RaiseEvent(escToClose);
                Flush(window);
                Assert.That(host.IsClosed, Is.True);
            }
            finally
            {
                host.Close();
            }
        });
    }

    [Test]
    public void DetachableInspectorWindow_TitlebarDoubleClick_TogglesPinCleanly()
    {
        AvaloniaTestFixture.RunWithSession(session =>
        {
            var host = DetachableInspectorHost.Show(
                session,
                new DetachableInspectorDescriptor
                {
                    Title = "Transform",
                    Content = new TextBlock { Text = "Body" },
                    DefaultWidth = 280,
                });

            try
            {
                var window = host.Window;
                Assert.That(window, Is.Not.Null);
                if (window is null)
                {
                    return;
                }

                Flush(window);
                Assert.That(window.IsPinned, Is.False);

                var pointer = new Pointer(1, PointerType.Mouse, isPrimary: true);
                var props = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);

                var firstDoubleClick = new PointerPressedEventArgs(
                    window.Titlebar,
                    pointer,
                    window,
                    new Point(60, 14),
                    timestamp: 100,
                    props,
                    KeyModifiers.None,
                    clickCount: 2);
                window.Titlebar.RaiseEvent(firstDoubleClick);
                Flush(window);

                Assert.That(firstDoubleClick.Handled, Is.True);
                Assert.That(window.IsPinned, Is.True);

                var secondDoubleClick = new PointerPressedEventArgs(
                    window.Titlebar,
                    pointer,
                    window,
                    new Point(60, 14),
                    timestamp: 200,
                    props,
                    KeyModifiers.None,
                    clickCount: 2);
                window.Titlebar.RaiseEvent(secondDoubleClick);
                Flush(window);

                Assert.That(secondDoubleClick.Handled, Is.True);
                Assert.That(window.IsPinned, Is.False);
            }
            finally
            {
                host.Close();
            }
        });
    }

    [Test]
    public void AiCopySplitButton_FlyoutClosed_DisposesResourceObservableBindings()
    {
        AvaloniaTestFixture.RunWithSession(session =>
        {
            session.Settings.Theme = DevToolsThemePreference.Dark;

            using var feedback = new CopyFeedbackState("Copy");
            var splitButton = new AiCopySplitButton
            {
                Feedback = feedback,
                Settings = session.Settings,
                ShowBudgetSelector = true,
                Actions =
                [
                    new AiCopyMenuAction("Action One", DevIconKind.Copy, static () => { }, Hint: "MD"),
                    new AiCopyMenuAction("Action Two", DevIconKind.Camera, static () => { }, IsSeparatorBefore: true, Hint: "PNG"),
                ],
            };

            var devWindow = new DevToolsWindow(session)
            {
                Width = 700,
                Height = 450,
                Content = new Border { Padding = new Thickness(12), Child = splitButton },
            };
            devWindow.Show();
            try
            {
                Flush(devWindow);

                var dropdownButton = splitButton.GetVisualDescendants()
                    .OfType<Button>()
                    .FirstOrDefault(b => b.Name == "PART_DropdownButton");
                Assert.That(dropdownButton, Is.Not.Null);
                if (dropdownButton is null)
                {
                    return;
                }

                dropdownButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Flush(devWindow);

                var weakFlyout = splitButton.LastOpenedFlyoutForTest;
                Assert.That(weakFlyout, Is.Not.Null);
                Flyout? flyout = null;
                Assert.That(weakFlyout?.TryGetTarget(out flyout), Is.True);
                Assert.That(flyout, Is.Not.Null);
                if (flyout?.Content is not Control flyoutRoot)
                {
                    Assert.Fail("Expected Flyout content root.");
                    return;
                }

                var actionIcon = flyoutRoot.GetVisualDescendants().OfType<DevIcon>().FirstOrDefault();
                var divider = flyoutRoot.GetVisualDescendants().OfType<Border>().FirstOrDefault(b => Math.Abs(b.Height - 1) < 0.01);
                Assert.That(actionIcon, Is.Not.Null);
                Assert.That(divider, Is.Not.Null);

                var darkIconBrush = actionIcon?.Foreground;
                var darkDividerBrush = divider?.Background;
                Assert.That(darkIconBrush, Is.Not.Null);
                Assert.That(darkDividerBrush, Is.Not.Null);

                // While open, theme change updates the bound icon and divider brushes.
                devWindow.RequestedThemeVariant = ThemeVariant.Light;
                Flush(devWindow);
                var lightIconBrush = actionIcon?.Foreground;
                var lightDividerBrush = divider?.Background;
                Assert.That(lightIconBrush, Is.Not.EqualTo(darkIconBrush));
                Assert.That(lightDividerBrush, Is.Not.EqualTo(darkDividerBrush));

                // Closing the flyout disposes all GetResourceObservable subscriptions (reverting bound values and stopping further theme updates).
                flyout.Hide();
                Flush(devWindow);

                var closedIconBrush = actionIcon?.Foreground;
                var closedDividerBrush = divider?.Background;
                Assert.That(closedIconBrush, Is.Not.EqualTo(lightIconBrush));
                Assert.That(closedDividerBrush, Is.Not.EqualTo(lightDividerBrush));

                devWindow.RequestedThemeVariant = ThemeVariant.Dark;
                Flush(devWindow);
                Assert.That(actionIcon?.Foreground, Is.EqualTo(closedIconBrush));
                Assert.That(divider?.Background, Is.EqualTo(closedDividerBrush));

                devWindow.RequestedThemeVariant = ThemeVariant.Light;
                Flush(devWindow);
                Assert.That(actionIcon?.Foreground, Is.EqualTo(closedIconBrush));
                Assert.That(divider?.Background, Is.EqualTo(closedDividerBrush));
            }
            finally
            {
                devWindow.Close();
            }
        });
    }

    [Test]
    public void LayoutView_ThicknessEditor_DarkTheme_UsesBoxInkForegroundAndCaret()
    {
        AvaloniaTestFixture.RunWithSession(session =>
        {
            session.Settings.Theme = DevToolsThemePreference.Dark;

            var target = new Border
            {
                Width = 120,
                Height = 60,
                Margin = new Thickness(4, 6, 8, 10),
                BorderThickness = new Thickness(2),
                Padding = new Thickness(5),
            };
            var hostWindow = new Window { Width = 300, Height = 200, Content = target };
            hostWindow.Show();

            using var layoutVm = new ElementLayoutViewModel(target);
            var layoutView = new LayoutView { ViewModel = layoutVm };
            var devWindow = new DevToolsWindow(session)
            {
                Width = 700,
                Height = 520,
                Content = layoutView,
            };
            devWindow.Show();
            try
            {
                Flush(hostWindow);
                Flush(devWindow);

                var sideEditors = layoutView.GetVisualDescendants()
                    .OfType<CommitTextBox>()
                    .Where(tb => tb.Classes.Contains("thickness-side-edit"))
                    .ToList();

                Assert.That(sideEditors, Has.Count.EqualTo(12));

                var expectedInk = Color.Parse("#18181B");
                foreach (var editor in sideEditors)
                {
                    Assert.That(editor.Foreground, Is.InstanceOf<ISolidColorBrush>());
                    Assert.That((editor.Foreground as ISolidColorBrush)?.Color, Is.EqualTo(expectedInk));
                    Assert.That(editor.CaretBrush, Is.InstanceOf<ISolidColorBrush>());
                    Assert.That((editor.CaretBrush as ISolidColorBrush)?.Color, Is.EqualTo(expectedInk));
                }
            }
            finally
            {
                devWindow.Close();
                hostWindow.Close();
            }
        });
    }

    [Test]
    public void LargeDensity_ScalesAddressBoxConsoleFindResourcesAndTabsWithoutClipping()
    {
        AvaloniaTestFixture.RunWithSession(session =>
        {
            session.Settings.Density = DevToolsDensity.Large;

            var target = new Border
            {
                Name = "DensityTarget",
                Resources = { ["AccentBrush"] = Brushes.CornflowerBlue },
            };
            var hostWindow = new Window { Width = 300, Height = 200, Content = target };
            hostWindow.Show();

            var devWindow = new DevToolsWindow(session) { Width = 1100, Height = 680 };
            devWindow.Show();
            try
            {
                Flush(hostWindow);
                Flush(devWindow);

                // Top-level tabs & Elements sub-tabs scale to match header height.
                var devTab = devWindow.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("dev-tab"));
                var devSubTab = devWindow.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("dev-subtab"));
                Assert.That(devTab.Bounds.Height, Is.EqualTo(35).Within(0.5));
                Assert.That(devSubTab.Bounds.Height, Is.EqualTo(33).Within(0.5));

                // AddressTextBox fills scaled address box without 20px lock.
                var addressBar = devWindow.GetVisualDescendants().OfType<PropertyAddressBar>().First();
                addressBar.FocusAddressInput();
                Flush(devWindow);
                var addressTextBox = addressBar.FindControl<TextBox>("AddressTextBox");
                Assert.That(addressTextBox, Is.Not.Null);
                Assert.That(addressTextBox?.Bounds.Height ?? 0, Is.GreaterThanOrEqualTo(26));

                // ElementResourcesView row & column header scale with Large density.
                devWindow.ViewModel.Elements.SelectTarget(target);
                devWindow.ViewModel.Elements.SelectedDetailsTab = ElementsDetailsTab.Resources;
                Flush(devWindow);
                var resView = devWindow.GetVisualDescendants().OfType<ElementResourcesView>().First();
                var resRow = resView.GetVisualDescendants().OfType<Border>().FirstOrDefault(b => b.Classes.Contains("dev-resource-row"));
                Assert.That(resRow, Is.Not.Null);
                Assert.That(resRow?.Bounds.Height ?? 0, Is.GreaterThanOrEqualTo(29.5));

                // Console Find box scales to 30px in Large density.
                devWindow.ViewModel.SelectView(DevToolsViewKind.Console);
                Flush(devWindow);
                var consoleView = devWindow.GetVisualDescendants().OfType<ConsoleView>().First();
                consoleView.OpenAndFocusFind();
                Flush(devWindow);
                var findBox = consoleView.FindControl<TextBox>("PART_FindTextBox");
                Assert.That(findBox, Is.Not.Null);
                Assert.That(findBox?.Bounds.Height ?? 0, Is.EqualTo(30).Within(0.5));
            }
            finally
            {
                devWindow.Close();
                hostWindow.Close();
            }
        });
    }

    [Test]
    public void SplitterPersistence_ClampsPixelWidthAndHeightToViewportWithoutMutatingSavedPreference()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            // Column pixel width clamping on narrow grid preserves stored desiredWidth.
            var colGrid = new Grid
            {
                ColumnDefinitions =
                [
                    new ColumnDefinition(1, GridUnitType.Star) { MinWidth = 300 },
                    new ColumnDefinition(GridLength.Auto),
                    new ColumnDefinition(430, GridUnitType.Pixel) { MinWidth = 280 },
                ],
            };
            var colSplitter = new GridSplitter { Width = 5, [Grid.ColumnProperty] = 1 };
            colGrid.Children.Add(colSplitter);

            double savedWidth = 850;
            using var colSub = SplitterPersistence.AttachColumnPixelWidth(
                colGrid,
                columnIndex: 2,
                colSplitter,
                () => savedWidth,
                w => savedWidth = w);

            var colWindow = new Window { Width = 760, Height = 400, Content = colGrid };
            colWindow.Show();
            try
            {
                Flush(colWindow);
                Assert.That(colGrid.ColumnDefinitions[2].Width.Value, Is.LessThanOrEqualTo(460.5));
                Assert.That(colGrid.ColumnDefinitions[2].Width.Value, Is.GreaterThanOrEqualTo(280));
                Assert.That(savedWidth, Is.EqualTo(850).Within(0.01));

                // Widening the window restores the original persisted width without having lost it.
                colWindow.Width = 1400;
                Flush(colWindow);
                Assert.That(colGrid.ColumnDefinitions[2].Width.Value, Is.EqualTo(850).Within(1.0));
                Assert.That(savedWidth, Is.EqualTo(850).Within(0.01));
            }
            finally
            {
                colWindow.Close();
            }

            // Row pixel height clamping on short grid preserves stored desiredHeight.
            var rowGrid = new Grid
            {
                RowDefinitions =
                [
                    new RowDefinition(GridLength.Auto),
                    new RowDefinition(1, GridUnitType.Star) { MinHeight = 100 },
                    new RowDefinition(GridLength.Auto),
                    new RowDefinition(230, GridUnitType.Pixel) { MinHeight = 120 },
                ],
            };
            rowGrid.Children.Add(new Border { Height = 40, [Grid.RowProperty] = 0 });
            var rowSplitter = new GridSplitter { Height = 5, [Grid.RowProperty] = 2 };
            rowGrid.Children.Add(rowSplitter);

            double savedHeight = 520;
            using var rowSub = SplitterPersistence.AttachRowPixelHeight(
                rowGrid,
                rowIndex: 3,
                rowSplitter,
                () => savedHeight,
                h => savedHeight = h);

            var rowWindow = new Window { Width = 500, Height = 360, Content = rowGrid };
            rowWindow.Show();
            try
            {
                Flush(rowWindow);
                Assert.That(rowGrid.RowDefinitions[3].Height.Value, Is.LessThanOrEqualTo(220.5));
                Assert.That(rowGrid.RowDefinitions[3].Height.Value, Is.GreaterThanOrEqualTo(120));
                Assert.That(savedHeight, Is.EqualTo(520).Within(0.01));
            }
            finally
            {
                rowWindow.Close();
            }
        });
    }

    [Test]
    public void BoxModelAdorner_IntersectWithViewport_ReturnsEmptyWhenOffscreenAndClipsPartialOverlap()
    {
        var bounds = new Rect(0, 0, 120, 60);
        var offscreenViewport = new Rect(200, 0, 300, 200);
        var partialViewport = new Rect(50, 20, 300, 200);

        Assert.Multiple(() =>
        {
            Assert.That(BoxModelAdorner.IntersectWithViewport(bounds, offscreenViewport), Is.EqualTo(default(Rect)));
            Assert.That(BoxModelAdorner.IntersectWithViewport(bounds, partialViewport), Is.EqualTo(new Rect(50, 20, 70, 40)));
            Assert.That(BoxModelAdorner.IntersectWithViewport(bounds, new Rect(0, 0, 0, 100)), Is.EqualTo(default(Rect)));
        });
    }

    [Test]
    public void DevToolsWindow_ComputeStartupPosition_AndShellGuards_HandleInvalidInputs()
    {
        var workingArea = new PixelRect(100, 50, 1280, 720);
        Assert.Multiple(() =>
        {
            Assert.That(DevToolsWindow.ComputeStartupPosition(workingArea, new Size(double.NaN, 500), 1.0), Is.EqualTo(workingArea.TopLeft));
            Assert.That(DevToolsWindow.ComputeStartupPosition(workingArea, new Size(800, double.PositiveInfinity), 1.0), Is.EqualTo(workingArea.TopLeft));
            Assert.That(DevToolsWindow.ComputeStartupPosition(workingArea, new Size(0, 500), 1.0), Is.EqualTo(workingArea.TopLeft));
        });

        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var app = Application.Current;
            Assert.That(app, Is.Not.Null);
            if (app is null)
            {
                return;
            }

            var options = new DevToolsOptions
            {
                PersistSettings = false,
                LaunchView = (DevToolsViewKind)999,
            };
            using var session = new DevToolsSession(app, options);
            var window = new DevToolsWindow(session);
            try
            {
                Assert.That(window.MinWidth, Is.EqualTo(DevToolsColumnDefaults.MinWindowWidth));
                Assert.That(window.MinHeight, Is.EqualTo(DevToolsColumnDefaults.MinWindowHeight));
                Assert.That(window.ViewModel.SelectedViewKind, Is.EqualTo(DevToolsViewKind.Elements));

                window.ViewModel.SelectView((DevToolsViewKind)1234);
                Assert.That(window.ViewModel.SelectedViewKind, Is.EqualTo(DevToolsViewKind.Elements));
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static void Flush(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }
}
