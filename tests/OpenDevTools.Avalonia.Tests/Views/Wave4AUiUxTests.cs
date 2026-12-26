using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Inspection.Properties;
using OpenDevTools.Avalonia.Inspection.Resources;
using OpenDevTools.Avalonia.Inspection.Styles;
using OpenDevTools.Avalonia.Services;
using OpenDevTools.Avalonia.Views;
using OpenDevTools.Avalonia.Views.Changes;
using OpenDevTools.Avalonia.Views.Elements;
using OpenDevTools.Avalonia.Views.Elements.Properties;
using OpenDevTools.Avalonia.Views.Events;

namespace OpenDevTools.Avalonia.Tests.Views;

[TestFixture]
public class Wave4AUiUxTests
{
    [Test]
    public void FilterTextBox_EscapeClearsTextFirst_ThenBubblesWhenEmpty()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var box = new FilterTextBox { Text = "abc", Width = 200 };
            var window = new Window { Width = 300, Height = 120, Content = box };
            window.Show();
            try
            {
                Flush(window);

                var firstEsc = new KeyEventArgs
                {
                    RoutedEvent = InputElement.KeyDownEvent,
                    Key = Key.Escape,
                };
                box.RaiseEvent(firstEsc);
                Assert.That(firstEsc.Handled, Is.True);
                Assert.That(box.Text, Is.Empty);

                var secondEsc = new KeyEventArgs
                {
                    RoutedEvent = InputElement.KeyDownEvent,
                    Key = Key.Escape,
                };
                box.RaiseEvent(secondEsc);
                Assert.That(secondEsc.Handled, Is.False);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void DevColorPicker_HexRgbAndHslHaveIdenticalHeight()
    {
        AvaloniaTestFixture.RunWithSession(session =>
        {
            var vm = new DevColorPickerViewModel(Color.FromArgb(0xCC, 0x3A, 0x86, 0xFF));
            var picker = new DevColorPicker { DataContext = vm, Width = 260, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
            var window = new DevToolsWindow(session)
            {
                Width = 360,
                Height = 420,
                Content = new Border { Padding = new Thickness(12), Child = picker },
            };
            window.Show();
            try
            {
                vm.InputFormat = ColorInputFormat.Hex;
                Flush(window);
                var hexHeight = picker.Bounds.Height;

                vm.InputFormat = ColorInputFormat.Rgb;
                Flush(window);
                var rgbHeight = picker.Bounds.Height;

                vm.InputFormat = ColorInputFormat.Hsl;
                Flush(window);
                var hslHeight = picker.Bounds.Height;

                Assert.That(rgbHeight, Is.EqualTo(hexHeight).Within(0.5));
                Assert.That(hslHeight, Is.EqualTo(hexHeight).Within(0.5));
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void StylesView_BindingAndResourceSetters_UseSourceBadgesWithoutTextHacks()
    {
        AvaloniaTestFixture.RunWithSession(session =>
        {
            var button = new Button { Name = "StyledBtn", Content = "Sample" };
            var host = new StackPanel
            {
                Resources =
                {
                    ["AccentFg"] = new SolidColorBrush(Color.FromRgb(0x60, 0xA5, 0xFA)),
                    ["CardBg"] = new SolidColorBrush(Color.FromRgb(0x28, 0x2C, 0x34)),
                },
                Styles =
                {
                    new Style(x => x.OfType<Button>().Name("StyledBtn"))
                    {
                        Setters =
                        {
                            new Setter(Control.TagProperty, new Binding("Title.DisplayName")),
                            new Setter(ToolTip.TipProperty, new TemplateBinding(ContentControl.ContentProperty)),
                            new Setter(Layoutable.MarginProperty, new CompiledBindingExtension()),
                            new Setter(TemplatedControl.BackgroundProperty, new DynamicResourceExtension("CardBg")),
                            new Setter(AutomationProperties.NameProperty, "Very long descriptive text value that should expand fluidly without hitting a fixed 340px clamp inside wide panes"),
                        },
                    },
                },
                Children = { button },
            };

            var hostWindow = new Window { Width = 400, Height = 200, Content = host };
            hostWindow.Show();
            using var stylesVm = new ElementStylesViewModel(
                button,
                session.SourceLocator,
                clipboardProvider: null,
                navigateToProperty: static _ => { },
                revealResource: static (_, _) => { });
            var stylesView = new StylesView { DataContext = stylesVm };
            var devWindow = new DevToolsWindow(session) { Width = 680, Height = 500, Content = stylesView };
            devWindow.Show();
            try
            {
                Flush(hostWindow);
                Flush(devWindow);

                var badges = stylesView.GetVisualDescendants()
                    .OfType<Border>()
                    .Where(b => b.Classes.Contains("dev-source-badge") && b.IsVisible)
                    .ToList();
                Assert.That(badges.Count, Is.GreaterThanOrEqualTo(3));

                var staticResItem = new ResourceSetterItem(
                    TemplatedControl.ForegroundProperty,
                    "AccentFg",
                    Brushes.CornflowerBlue,
                    isDynamic: false,
                    clipboardProvider: null,
                    navigateToProperty: static _ => { });
                Assert.That(staticResItem.BadgeText, Is.EqualTo("StaticRes"));
                Assert.That(staticResItem.IsDynamicResource, Is.False);
                Assert.That(staticResItem.BadgeIconKind, Is.EqualTo(DevIconKind.Diamond));

                var allTextBlocks = stylesView.GetVisualDescendants()
                    .OfType<TextBlock>()
                    .Where(t => t.IsEffectivelyVisible)
                    .ToList();
                Assert.That(allTextBlocks.Any(t => t.Text is "{" or "}" or "(" or ")"), Is.False);
                Assert.That(allTextBlocks.Any(t => Math.Abs(t.MaxWidth - 340) < 0.01), Is.False);
            }
            finally
            {
                devWindow.Close();
                hostWindow.Close();
            }
        });
    }

    [Test]
    public void ElementResourcesView_SplitterAndDetailRowToggleCleanly()
    {
        AvaloniaTestFixture.RunWithSession(session =>
        {
            var border = new Border
            {
                Resources =
                {
                    ["SurfaceBrush"] = new SolidColorBrush(Color.FromRgb(0x1E, 0x1F, 0x22)),
                    ["LongNote"] = string.Join('\n', Enumerable.Range(1, 30).Select(i => $"Resource line {i}: sample payload value")),
                },
            };

            using var vm = new ElementResourcesViewModel(border, session, static () => null, isInitiallyActive: true);
            var view = new ElementResourcesView { DataContext = vm };
            var devWindow = new DevToolsWindow(session) { Width = 540, Height = 460, Content = view };
            devWindow.Show();
            try
            {
                Flush(devWindow);

                var rootGrid = view.FindControl<Grid>("RootGrid");
                var splitter = view.FindControl<GridSplitter>("DetailSplitter");
                Assert.That(rootGrid, Is.Not.Null);
                Assert.That(splitter, Is.Not.Null);
                Assert.That(splitter?.IsVisible, Is.False);
                Assert.That(rootGrid?.RowDefinitions[4].MinHeight, Is.EqualTo(0));

                vm.SelectedResource = vm.Resources.First(r => r.KeyDisplayText == "LongNote");
                Flush(devWindow);

                Assert.That(splitter?.IsVisible, Is.True);
                Assert.That(rootGrid?.RowDefinitions[4].MinHeight, Is.EqualTo(96));
                var detailScroll = view.GetVisualDescendants()
                    .OfType<Border>()
                    .First(b => Grid.GetRow(b) == 4)
                    .GetVisualDescendants()
                    .OfType<ScrollViewer>()
                    .FirstOrDefault();
                Assert.That(detailScroll, Is.Not.Null);

                vm.SelectedResource = null;
                Flush(devWindow);
                Assert.That(splitter?.IsVisible, Is.False);
                Assert.That(rootGrid?.RowDefinitions[4].MinHeight, Is.EqualTo(0));
            }
            finally
            {
                devWindow.Close();
            }
        });
    }

    [Test]
    public void DensityModes_ScaleFilterTextBoxSegmentedControlAndMinActionsWidth()
    {
        AvaloniaTestFixture.RunWithSession(session =>
        {
            var host = new Border { Name = "HostTarget", Width = 100, Height = 40, Background = Brushes.SlateBlue };
            var hostWindow = new Window { Width = 200, Height = 120, Content = host };
            hostWindow.Show();

            var devWindow = new DevToolsWindow(session) { Width = 1100, Height = 680 };
            devWindow.Show();
            try
            {
                Flush(hostWindow);
                Flush(devWindow);

                MeasureDensity(session, devWindow, DevToolsDensity.Compact, out var normTop, out var normFilter, out var normSeg, out var normActions);
                MeasureDensity(session, devWindow, DevToolsDensity.Comfortable, out var comfTop, out var comfFilter, out var comfSeg, out var comfActions);
                MeasureDensity(session, devWindow, DevToolsDensity.Large, out var largeTop, out var largeFilter, out var largeSeg, out var largeActions);

                Assert.That(normTop, Is.EqualTo(28).Within(0.5));
                Assert.That(comfTop, Is.EqualTo(32).Within(0.5));
                Assert.That(largeTop, Is.EqualTo(36).Within(0.5));

                Assert.That(normFilter, Is.EqualTo(22).Within(0.5));
                Assert.That(comfFilter, Is.EqualTo(26).Within(0.5));
                Assert.That(largeFilter, Is.EqualTo(30).Within(0.5));

                Assert.That(normSeg, Is.EqualTo(22).Within(0.5));
                Assert.That(comfSeg, Is.EqualTo(26).Within(0.5));
                Assert.That(largeSeg, Is.EqualTo(30).Within(0.5));

                Assert.That(normActions, Is.EqualTo(46).Within(0.5));
                Assert.That(comfActions, Is.EqualTo(54).Within(0.5));
                Assert.That(largeActions, Is.EqualTo(62).Within(0.5));
            }
            finally
            {
                devWindow.Close();
                hostWindow.Close();
            }
        });
    }

    [Test]
    public void DevToolsWindow_CtrlF_FocusesActiveTabFilterBox()
    {
        AvaloniaTestFixture.RunWithSession(session =>
        {
            var target = new Border { Name = "SampleCard", Background = Brushes.Gray };
            var hostWindow = new Window { Width = 300, Height = 200, Content = target };
            hostWindow.Show();
            session.ChangeLedger.RecordMutation(new PropertyMutationRecord(
                target,
                "Border#SampleCard.Background",
                nameof(Border.Background),
                Border.BackgroundProperty,
                Brushes.Gray,
                Brushes.Teal,
                DateTimeOffset.Now,
                RootTarget: target,
                OldPriority: BindingPriority.LocalValue,
                HadLocalValue: true));

            var devWindow = new DevToolsWindow(session) { Width = 1100, Height = 680 };
            devWindow.Show();
            try
            {
                Flush(hostWindow);
                Flush(devWindow);

                // Changes tab
                devWindow.ViewModel.SelectView(DevToolsViewKind.Changes);
                Flush(devWindow);
                var changesBox = devWindow.GetVisualDescendants().OfType<ChangesView>().First().FindControl<FilterTextBox>("ChangesFilterBox");
                Assert.That(changesBox, Is.Not.Null);
                devWindow.RaiseEvent(CreateCtrlF());
                Flush(devWindow);
                Assert.That(changesBox?.IsFocused, Is.True);

                // Events tab
                devWindow.ViewModel.SelectView(DevToolsViewKind.Events);
                Flush(devWindow);
                var eventsBox = devWindow.GetVisualDescendants().OfType<EventsView>().First().FindControl<FilterTextBox>("EventsFilterBox");
                Assert.That(eventsBox, Is.Not.Null);
                devWindow.RaiseEvent(CreateCtrlF());
                Flush(devWindow);
                Assert.That(eventsBox?.IsFocused, Is.True);

                // Elements sub-tabs: Styles, Resources, Events
                devWindow.ViewModel.SelectView(DevToolsViewKind.Elements);
                Flush(devWindow);
                var elementsVm = devWindow.GetVisualDescendants().OfType<ElementsView>().First().ViewModel;
                Assert.That(elementsVm, Is.Not.Null);
                if (elementsVm is null)
                {
                    return;
                }

                elementsVm.SelectedDetailsTab = ElementsDetailsTab.Styles;
                Flush(devWindow);
                var stylesView = devWindow.GetVisualDescendants().OfType<StylesView>().First();
                var stylesBox = stylesView.FindControl<FilterTextBox>("SetterFilterBox");
                stylesView.RaiseEvent(CreateCtrlF());
                Flush(devWindow);
                Assert.That(stylesBox?.IsFocused, Is.True);

                elementsVm.SelectedDetailsTab = ElementsDetailsTab.Resources;
                Flush(devWindow);
                var resView = devWindow.GetVisualDescendants().OfType<ElementResourcesView>().First();
                var resBox = resView.FindControl<FilterTextBox>("ResourceFilterBox");
                resView.RaiseEvent(CreateCtrlF());
                Flush(devWindow);
                Assert.That(resBox?.IsFocused, Is.True);

                elementsVm.SelectedDetailsTab = ElementsDetailsTab.Events;
                Flush(devWindow);
                var elemEventsView = devWindow.GetVisualDescendants().OfType<ElementEventsView>().First();
                var elemEventsBox = elemEventsView.FindControl<FilterTextBox>("ElementEventsFilterBox");
                elemEventsView.RaiseEvent(CreateCtrlF());
                Flush(devWindow);
                Assert.That(elemEventsBox?.IsFocused, Is.True);
            }
            finally
            {
                devWindow.Close();
                hostWindow.Close();
            }
        });
    }

    [Test]
    public void CaptureWave4AScreenshots_WhenEnvVarSet()
    {
        var outputDir = Environment.GetEnvironmentVariable("ODT_CAPTURE_SCREENSHOTS");
        if (string.IsNullOrWhiteSpace(outputDir))
        {
            return;
        }

        Directory.CreateDirectory(outputDir);
        AvaloniaTestFixture.RunWithSession(session =>
        {
            session.Settings.Theme = DevToolsThemePreference.Dark;

            var button = new Button { Name = "StyledBtn", Content = "Sample Button" };
            var host = new StackPanel
            {
                Resources =
                {
                    ["AccentFg"] = new SolidColorBrush(Color.FromRgb(0x60, 0xA5, 0xFA)),
                    ["CardBg"] = new SolidColorBrush(Color.FromRgb(0x28, 0x2C, 0x34)),
                    ["SurfaceBrush"] = new SolidColorBrush(Color.FromRgb(0x1E, 0x1F, 0x22)),
                    ["AccentBrush"] = new SolidColorBrush(Color.FromRgb(0x5B, 0xA4, 0xFC)),
                    ["LongNote"] = string.Join('\n', Enumerable.Range(1, 18).Select(i => $"Line {i}: sample multiline resource value for scrolling preview")),
                },
                Styles =
                {
                    new Style(x => x.OfType<Button>().Name("StyledBtn"))
                    {
                        Setters =
                        {
                            new Setter(Control.TagProperty, new Binding("ViewModel.Title.DisplayName")),
                            new Setter(ToolTip.TipProperty, new TemplateBinding(ContentControl.ContentProperty)),
                            new Setter(TemplatedControl.BackgroundProperty, new DynamicResourceExtension("CardBg")),
                            new Setter(TemplatedControl.ForegroundProperty, new SolidColorBrush(Color.FromRgb(0x60, 0xA5, 0xFA))),
                            new Setter(AutomationProperties.NameProperty, "A very long descriptive accessibility text value proving fluid width without 340px clamping"),
                        },
                    },
                },
                Children = { button },
            };
            var hostWindow = new Window { Width = 360, Height = 180, Content = host };
            hostWindow.Show();
            Flush(hostWindow);

            // 1. DevToolsWindow in Large density mode
            session.Settings.Density = DevToolsDensity.Large;
            var devWindow = new DevToolsWindow(session) { Width = 1160, Height = 640 };
            devWindow.Show();
            try
            {
                Flush(devWindow);
                SaveWindowPng(devWindow, Path.Combine(outputDir, "wave4a_elements_large_density.png"));
            }
            finally
            {
                devWindow.Close();
            }

            // 2. StylesView with semantic source badges
            session.Settings.Density = DevToolsDensity.Compact;
            using (var stylesVm = new ElementStylesViewModel(
                       button,
                       session.SourceLocator,
                       clipboardProvider: null,
                       navigateToProperty: static _ => { },
                       revealResource: static (_, _) => { }))
            {
                var stylesWin = new DevToolsWindow(session)
                {
                    Width = 760,
                    Height = 460,
                    Content = new StylesView { DataContext = stylesVm },
                };
                stylesWin.Show();
                try
                {
                    Flush(stylesWin);
                    SaveWindowPng(stylesWin, Path.Combine(outputDir, "wave4a_styles_badges.png"));
                }
                finally
                {
                    stylesWin.Close();
                }
            }

            // 3. ElementResourcesView with GridSplitter & scrollable detail strip
            using (var resVm = new ElementResourcesViewModel(button, session, static () => null, isInitiallyActive: true))
            {
                var resWin = new DevToolsWindow(session)
                {
                    Width = 620,
                    Height = 520,
                    Content = new ElementResourcesView { DataContext = resVm },
                };
                resWin.Show();
                try
                {
                    Flush(resWin);
                    resVm.SelectedResource = resVm.Resources.FirstOrDefault(r => r.KeyDisplayText == "LongNote") ?? resVm.Resources.FirstOrDefault();
                    Flush(resWin);
                    SaveWindowPng(resWin, Path.Combine(outputDir, "wave4a_resources_splitter.png"));
                }
                finally
                {
                    resWin.Close();
                }
            }

            // 4 & 5. DevColorPicker HEX vs RGB
            var pickerVm = new DevColorPickerViewModel(Color.FromArgb(0xCC, 0x3A, 0x86, 0xFF));
            var pickerWin = new DevToolsWindow(session)
            {
                Width = 310,
                Height = 360,
                Content = new Border
                {
                    Padding = new Thickness(12),
                    Child = new DevColorPicker { DataContext = pickerVm, VerticalAlignment = VerticalAlignment.Top },
                },
            };
            pickerWin.Show();
            try
            {
                pickerVm.InputFormat = ColorInputFormat.Hex;
                Flush(pickerWin);
                SaveWindowPng(pickerWin, Path.Combine(outputDir, "wave4a_colorpicker_hex.png"));

                pickerVm.InputFormat = ColorInputFormat.Rgb;
                Flush(pickerWin);
                SaveWindowPng(pickerWin, Path.Combine(outputDir, "wave4a_colorpicker_rgb.png"));
            }
            finally
            {
                pickerWin.Close();
                hostWindow.Close();
            }
        });
    }

    private static void MeasureDensity(
        DevToolsSession session,
        DevToolsWindow window,
        DevToolsDensity density,
        out double topbarHeight,
        out double filterHeight,
        out double segHeight,
        out double minActionsWidth)
    {
        session.Settings.Density = density;
        window.ViewModel.SelectView(DevToolsViewKind.Elements);
        Flush(window);

        var topbar = window.GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("dev-topbar"));
        var filter = window.GetVisualDescendants().OfType<FilterTextBox>().First(f => f.IsEffectivelyVisible);
        var seg = window.GetVisualDescendants().OfType<SegmentedControl>().First(s => s.IsEffectivelyVisible);
        var rowPanel = window.GetVisualDescendants().OfType<PropertyValueRowPanel>().FirstOrDefault();

        topbarHeight = topbar.Bounds.Height;
        filterHeight = filter.Bounds.Height;
        segHeight = seg.Bounds.Height;
        minActionsWidth = rowPanel?.MinActionsWidth ?? -1;
    }

    private static KeyEventArgs CreateCtrlF() => new()
    {
        RoutedEvent = InputElement.KeyDownEvent,
        Key = Key.F,
        KeyModifiers = KeyModifiers.Control,
    };

    private static void SaveWindowPng(Window window, string path)
    {
        var size = new PixelSize(
            Math.Max(1, (int)Math.Ceiling(window.Bounds.Width)),
            Math.Max(1, (int)Math.Ceiling(window.Bounds.Height)));
        using var bitmap = new RenderTargetBitmap(size, new Vector(96, 96));
        bitmap.Render(window);
        bitmap.Save(path);
    }

    private static void Flush(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }
}
