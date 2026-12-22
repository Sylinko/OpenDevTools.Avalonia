using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using OpenDevTools.Avalonia.Common;
using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Views.Elements.Properties;

namespace OpenDevTools.Avalonia.Tests.Controls;

[TestFixture]
public class SegmentedAndOverflowControlsTests
{
    private sealed class FakeTabItem(string title, DevIconKind iconKind) : ObservableObject, IOverflowTabItem
    {
        public string Title { get; } = title;

        public DevIconKind IconKind { get; } = iconKind;

        public bool IsSelected
        {
            get;
            set => SetProperty(ref field, value);
        }

        public int BadgeCount => 0;

        public ICommand SelectCommand { get; } = new RelayCommand(() => { });
    }

    [Test]
    public void SegmentedControl_SyncsSelectedOptionTwoWayAndPseudoClass()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var itemA = new SegmentedControlItem { Content = "A", Value = "alpha" };
            var itemB = new SegmentedControlItem { Content = "B", Value = "beta" };
            var segmented = new SegmentedControl
            {
                Items = { itemA, itemB },
                SelectedOption = "beta",
            };

            segmented.Template = new global::Avalonia.Controls.Templates.FuncControlTemplate<SegmentedControl>((_, nameScope) =>
            {
                var presenter = new global::Avalonia.Controls.Presenters.ItemsPresenter { Name = "PART_ItemsPresenter" };
                nameScope.Register("PART_ItemsPresenter", presenter);
                return presenter;
            });

            var window = new Window { Content = segmented };
            window.Show();
            try
            {
                window.UpdateLayout();
                Assert.That(segmented.SelectedIndex, Is.EqualTo(1));
                Assert.That(itemB.IsSelected, Is.True);
                Assert.That(itemB.Classes, Does.Contain(":selected"));

                segmented.SelectContainer(itemA);
                window.UpdateLayout();
                Assert.That(segmented.SelectedOption, Is.EqualTo("alpha"));
                Assert.That(itemA.IsSelected, Is.True);
                Assert.That(itemB.IsSelected, Is.False);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void OverflowTabBar_ShowsAllWhenWide_AndOverflowsTrailingTabsWhenNarrow()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var tabs = new[]
            {
                new FakeTabItem("Elements", DevIconKind.Elements) { IsSelected = true },
                new FakeTabItem("Changes", DevIconKind.Changes),
                new FakeTabItem("Events", DevIconKind.Events),
                new FakeTabItem("Console", DevIconKind.Console),
                new FakeTabItem("HotKeys", DevIconKind.HotKeys),
                new FakeTabItem("Settings", DevIconKind.Settings),
            };

            var bar = new OverflowTabBar { ItemsSource = tabs };
            var window = new Window { Width = 900, Height = 60, Content = bar };
            window.Show();
            try
            {
                window.UpdateLayout();
                Assert.That(bar.VisibleTabCount, Is.EqualTo(tabs.Length));
                Assert.That(bar.OverflowItems, Is.Empty);
                Assert.That(bar.HasSelectedInOverflow, Is.False);

                // Select last tab then narrow window so it overflows.
                tabs[0].IsSelected = false;
                tabs[^1].IsSelected = true;
                window.Width = 240;
                bar.Measure(new Size(240, 28));
                bar.Arrange(new Rect(0, 0, 240, 28));

                Assert.That(bar.VisibleTabCount, Is.LessThan(tabs.Length));
                Assert.That(bar.OverflowItems, Is.Not.Empty);
                Assert.That(bar.HasSelectedInOverflow, Is.True);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void ToolTipAssist_PassThrough_DisablesHitTestingOnToolTipAndPopup()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var toolTip = new ToolTip { Content = "Hint" };
            var popup = new Popup { Child = toolTip };
            var window = new Window { Content = new Border() };
            window.Show();
            try
            {
                ToolTipAssist.SetIsPassThrough(toolTip, true);
                popup.PlacementTarget = window;
                popup.IsOpen = true;
                window.UpdateLayout();

                Assert.That(toolTip.IsHitTestVisible, Is.False);
                Assert.That(popup.IsHitTestVisible, Is.False);
            }
            finally
            {
                popup.IsOpen = false;
                window.Close();
            }
        });
    }

    [Test]
    public void ToolTipAssist_ShowWhenTrimmed_SetsTipOnlyWhenCollapsed()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var shortText = new TextBlock
            {
                Text = "Width",
                Width = 200,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            var longText = new TextBlock
            {
                Text = "VeryLongPropertyNameThatDefinitelyOverflowsContainerWidth",
                Width = 60,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };

            ToolTipAssist.SetShowWhenTrimmed(shortText, true);
            ToolTipAssist.SetShowWhenTrimmed(longText, true);

            var window = new Window
            {
                Width = 300,
                Height = 120,
                Content = new StackPanel
                {
                    HorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment.Left,
                    Children = { shortText, longText },
                },
            };
            window.Show();
            try
            {
                window.UpdateLayout();
                ToolTipAssist.UpdateTrimmedToolTip(shortText);
                ToolTipAssist.UpdateTrimmedToolTip(longText);

                Assert.That(ToolTip.GetTip(shortText), Is.Null);
                Assert.That(ToolTip.GetTip(longText), Is.EqualTo(longText.Text));
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void PropertyValueRowPanel_ClampsWidthToMaxValueWidth()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var inner = new Border { Height = 20, HorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment.Stretch };
            var actions = new Border { Width = 50, Height = 20, HorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment.Left };
            var panel = new PropertyValueRowPanel
            {
                MaxValueWidth = 300,
                MinActionsWidth = 60,
                ColumnSpacing = 6,
                Children = { inner, actions },
            };

            panel.Measure(new Size(600, 24));
            panel.Arrange(new Rect(0, 0, 600, 24));
            Assert.That(inner.Bounds.Width, Is.EqualTo(300));
            Assert.That(actions.Bounds.Left, Is.EqualTo(306));

            panel.Measure(new Size(220, 24));
            panel.Arrange(new Rect(0, 0, 220, 24));
            Assert.That(inner.Bounds.Width, Is.EqualTo(154));
        });
    }

    [Test]
    public void ListBoxAssist_AlternateRows_UpdatesParityOnPrepareIndexChangeAndClear()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var items = new BulkObservableCollection<string>();
            items.ReplaceAll(["row-0", "row-1", "row-2", "row-3"]);

            var listBox = new ListBox
            {
                Width = 240,
                Height = 200,
                ItemsSource = items,
            };
            ListBoxAssist.SetAlternateRows(listBox, true);

            var window = new Window { Width = 260, Height = 220, Content = listBox };
            window.Show();
            try
            {
                window.UpdateLayout();
                global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                var c0 = listBox.ContainerFromIndex(0);
                var c1 = listBox.ContainerFromIndex(1);
                var c2 = listBox.ContainerFromIndex(2);
                Assert.Multiple(() =>
                {
                    Assert.That(c0?.Classes.Contains("alt-row"), Is.False);
                    Assert.That(c1?.Classes.Contains("alt-row"), Is.True);
                    Assert.That(c2?.Classes.Contains("alt-row"), Is.False);
                });

                // Remove first item: surviving rows preserve their visual zebra parity via 1-bit parity offset.
                items.RemoveFirst(1);
                window.UpdateLayout();
                global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                Assert.Multiple(() =>
                {
                    Assert.That(listBox.ContainerFromIndex(0)?.Classes.Contains("alt-row"), Is.True);
                    Assert.That(listBox.ContainerFromIndex(1)?.Classes.Contains("alt-row"), Is.False);
                    Assert.That(listBox.ContainerFromIndex(2)?.Classes.Contains("alt-row"), Is.True);
                });

                // Reset restores the baseline 0-based parity offset.
                items.ReplaceAll(["fresh-0", "fresh-1", "fresh-2"]);
                window.UpdateLayout();
                global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                Assert.Multiple(() =>
                {
                    Assert.That(listBox.ContainerFromIndex(0)?.Classes.Contains("alt-row"), Is.False);
                    Assert.That(listBox.ContainerFromIndex(1)?.Classes.Contains("alt-row"), Is.True);
                    Assert.That(listBox.ContainerFromIndex(2)?.Classes.Contains("alt-row"), Is.False);
                });

                ListBoxAssist.SetAlternateRows(listBox, false);
                Assert.That(listBox.ContainerFromIndex(1)?.Classes.Contains("alt-row"), Is.False);
            }
            finally
            {
                window.Close();
            }
        });
    }
}
