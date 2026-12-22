using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenDevTools.Avalonia.Controls;

namespace OpenDevTools.Avalonia.Tests.Controls;

[TestFixture]
public sealed class VariableHeightVirtualizingStackPanelTests
{
    [Test]
    public void ExpandingItem_DoesNotPolluteUnmeasuredEstimates_OrShiftItemAbove()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var rows = Enumerable.Range(0, 100).Select(_ => new DynamicRowItem(27)).ToArray();
            using var context = CreateDataTarget(rows, estimatedItemHeight: 27, windowHeight: 300);

            context.ScrollViewer.Offset = new Vector(0, 2000);
            SettleLayout(context);

            var initialExtent = context.ScrollViewer.Extent.Height;
            var upperItem = context.ItemsControl.ContainerFromIndex(76);
            Assert.That(upperItem, Is.Not.Null);
            var upperYBefore = upperItem?.TranslatePoint(default, context.ScrollViewer)?.Y;

            // Expand row 78 drastically; unmeasured rows must retain the 27px baseline estimate.
            rows[78].SetHeight(240);
            SettleLayout(context);

            var upperYAfter = upperItem?.TranslatePoint(default, context.ScrollViewer)?.Y;
            Assert.Multiple(() =>
            {
                Assert.That(context.ScrollViewer.Extent.Height - initialExtent, Is.EqualTo(213).Within(1.0));
                Assert.That(upperYAfter, Is.EqualTo(upperYBefore).Within(1.0));
            });

            rows[78].SetHeight(27);
            SettleLayout(context);
            Assert.That(context.ScrollViewer.Extent.Height, Is.EqualTo(initialExtent).Within(1.0));
        });
    }

    [Test]
    public void LeadingRemoval_PreservesVisibleAnchor_AndUpdatesAlternateRowClasses()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var rows = Enumerable.Range(0, 40).Select(_ => new DynamicRowItem(27)).ToArray();
            using var context = CreateListBoxTarget(rows, estimatedItemHeight: 27, windowHeight: 270, stripItemChrome: true);

            context.ScrollViewer.Offset = new Vector(0, 405); // Top item is index 15.
            SettleLayout(context);

            var anchorItem = context.Items[15];
            var anchorContainerBefore = context.ListBox.ContainerFromIndex(15);
            Assert.That(anchorContainerBefore, Is.Not.Null);
            var anchorYBefore = anchorContainerBefore?.TranslatePoint(default, context.ScrollViewer)?.Y;
            var altBefore = anchorContainerBefore?.Classes.Contains("alt-row");

            // Remove 1 leading item: index 15 shifts to 14, preserving its visual alt-row parity while keeping neighbors alternating.
            context.Items.RemoveAt(0);
            SettleLayout(context);

            var newIndex = context.Items.IndexOf(anchorItem);
            var anchorContainerAfter = context.ListBox.ContainerFromIndex(newIndex);
            var anchorYAfter = anchorContainerAfter?.TranslatePoint(default, context.ScrollViewer)?.Y;
            Assert.Multiple(() =>
            {
                Assert.That(newIndex, Is.EqualTo(14));
                Assert.That(anchorContainerAfter, Is.Not.Null);
                Assert.That(anchorYAfter, Is.EqualTo(anchorYBefore).Within(1.0));
                Assert.That(altBefore, Is.True);
                Assert.That(anchorContainerAfter?.Classes.Contains("alt-row"), Is.True);
                Assert.That(context.ListBox.ContainerFromIndex(newIndex + 1)?.Classes.Contains("alt-row"), Is.False);
            });
        });
    }

    [Test]
    public void EqualExtentLeadingEvictionAndTailAppend_PreservesVisibleAnchor()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var rows = Enumerable.Range(0, 40).Select(_ => new DynamicRowItem(27)).ToArray();
            using var context = CreateListBoxTarget(rows, estimatedItemHeight: 27, windowHeight: 270, stripItemChrome: true);

            context.ScrollViewer.Offset = new Vector(0, 405); // Row 15 at top.
            SettleLayout(context);

            var extentBefore = context.ScrollViewer.Extent.Height;
            var anchorItem = context.Items[17];
            var anchorContainerBefore = context.ListBox.ContainerFromIndex(17);
            Assert.That(anchorContainerBefore, Is.Not.Null);
            var anchorYBefore = anchorContainerBefore?.TranslatePoint(default, context.ScrollViewer)?.Y;
            var altBefore = anchorContainerBefore?.Classes.Contains("alt-row");

            // Remove 5 leading items and append 5 tail items in the same layout pass so Extent stays 1080.
            for (var i = 0; i < 5; i++)
            {
                context.Items.RemoveAt(0);
            }

            for (var i = 0; i < 5; i++)
            {
                context.Items.Add(new DynamicRowItem(27));
            }

            SettleLayout(context);

            var newIndex = context.Items.IndexOf(anchorItem);
            var anchorContainerAfter = context.ListBox.ContainerFromIndex(newIndex);
            var anchorYAfter = anchorContainerAfter?.TranslatePoint(default, context.ScrollViewer)?.Y;
            Assert.Multiple(() =>
            {
                Assert.That(context.ScrollViewer.Extent.Height, Is.EqualTo(extentBefore).Within(1.0));
                Assert.That(newIndex, Is.EqualTo(12));
                Assert.That(anchorContainerAfter, Is.Not.Null);
                Assert.That(anchorYAfter, Is.EqualTo(anchorYBefore).Within(1.0));
                Assert.That(altBefore, Is.True);
                Assert.That(anchorContainerAfter?.Classes.Contains("alt-row"), Is.True);
                Assert.That(context.ListBox.ContainerFromIndex(newIndex + 1)?.Classes.Contains("alt-row"), Is.False);
            });
        });
    }

    [Test]
    public void EvictingFocusedTabOnceActiveElement_DoesNotLeakGhostChild()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var rows = Enumerable.Range(0, 20).Select(_ => new DynamicRowItem(27)).ToArray();
            using var context = CreateListBoxTarget(rows, estimatedItemHeight: 27, windowHeight: 270, stripItemChrome: true);
            SettleLayout(context);

            var firstContainer = context.ListBox.ContainerFromIndex(0);
            Assert.That(firstContainer, Is.Not.Null);
            if (firstContainer is null)
            {
                return;
            }

            var removedItem = context.Items[0];
            KeyboardNavigation.SetTabOnceActiveElement(context.ListBox, firstContainer);
            context.Items.RemoveAt(0);

            // Immediately upon removal, the evicted focused container must be detached and cleared
            // from TabOnceActiveElement before the next layout pass can recycle it from the pool.
            Assert.Multiple(() =>
            {
                Assert.That(context.Panel.Children.Contains(firstContainer), Is.False);
                Assert.That(KeyboardNavigation.GetTabOnceActiveElement(context.ListBox), Is.Not.SameAs(firstContainer));
            });

            SettleLayout(context);

            Assert.Multiple(() =>
            {
                Assert.That(KeyboardNavigation.GetTabOnceActiveElement(context.ListBox), Is.Not.SameAs(firstContainer));
                Assert.That(firstContainer.DataContext, Is.Not.SameAs(removedItem));
                Assert.That(context.Panel.Children.Count, Is.EqualTo(context.Panel.GetRealizedContainers().Count()));
                if (context.Panel.Children.Contains(firstContainer))
                {
                    var recycledIndex = context.Panel.IndexFromContainer(firstContainer);
                    Assert.That(recycledIndex, Is.GreaterThanOrEqualTo(0));
                    Assert.That(context.ListBox.ContainerFromIndex(recycledIndex), Is.SameAs(firstContainer));
                }
            });
        });
    }

    [Test]
    public void ViewportHeightGrowth_RealizesNewlyVisibleRowsWithoutScrolling()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var rows = Enumerable.Range(0, 40).Select(_ => new DynamicRowItem(30)).ToArray();
            using var context = CreateDataTarget(
                rows,
                estimatedItemHeight: 30,
                windowHeight: 150,
                cacheLength: 0,
                recycleHysteresisLength: 0);

            context.ScrollViewer.Offset = new Vector(0, 0);
            SettleLayout(context);
            Assert.That(context.ItemsControl.ContainerFromIndex(10), Is.Null);

            context.Window.Height = 420;
            SettleLayout(context);
            Assert.That(context.ItemsControl.ContainerFromIndex(10), Is.Not.Null);
        });
    }

    [Test]
    public void FocusedElement_SurvivesScrollOut_ShiftsOnMutations_Reclaims_AndRecyclesOnFocusLeave()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var rows = Enumerable.Range(0, 50).Select(_ => new DynamicRowItem(30)).ToArray();
            using var context = CreateListBoxTarget(rows, estimatedItemHeight: 30, windowHeight: 240, stripItemChrome: true);
            context.ScrollViewer.Offset = new Vector(0, 0);
            SettleLayout(context);

            var targetItem = context.Items[2];
            var targetContainer = context.ListBox.ContainerFromIndex(2);
            Assert.That(targetContainer, Is.Not.Null);
            if (targetContainer is null)
            {
                return;
            }

            KeyboardNavigation.SetTabOnceActiveElement(context.ListBox, targetContainer);

            // Scroll far away so row 2 leaves the realized window.
            context.ScrollViewer.Offset = new Vector(0, 900);
            SettleLayout(context);

            Assert.Multiple(() =>
            {
                Assert.That(context.Panel.Children.Contains(targetContainer), Is.True);
                Assert.That(context.ListBox.ContainerFromIndex(2), Is.SameAs(targetContainer));
                Assert.That(context.Panel.IndexFromContainer(targetContainer), Is.EqualTo(2));
            });

            // Insert at head: focused element index shifts from 2 to 3.
            context.Items.Insert(0, new DynamicRowItem(30));
            SettleLayout(context);
            Assert.Multiple(() =>
            {
                Assert.That(context.Items.IndexOf(targetItem), Is.EqualTo(3));
                Assert.That(context.ListBox.ContainerFromIndex(3), Is.SameAs(targetContainer));
                Assert.That(context.Panel.IndexFromContainer(targetContainer), Is.EqualTo(3));
            });

            // Remove at head: index shifts back from 3 to 2.
            context.Items.RemoveAt(0);
            SettleLayout(context);
            Assert.That(context.ListBox.ContainerFromIndex(2), Is.SameAs(targetContainer));

            // Scroll back: same container is reclaimed into its slot.
            context.ScrollViewer.Offset = new Vector(0, 0);
            SettleLayout(context);
            Assert.That(context.ListBox.ContainerFromIndex(2), Is.SameAs(targetContainer));

            // Scroll away again, then move TabOnceActiveElement elsewhere: focused container must recycle cleanly.
            context.ScrollViewer.Offset = new Vector(0, 900);
            SettleLayout(context);
            var otherContainer = context.ListBox.ContainerFromIndex(32);
            Assert.That(otherContainer, Is.Not.Null);
            KeyboardNavigation.SetTabOnceActiveElement(context.ListBox, otherContainer);
            context.ScrollViewer.Offset = new Vector(0, 960);
            SettleLayout(context);

            Assert.Multiple(() =>
            {
                Assert.That(context.Panel.Children.Contains(targetContainer), Is.False);
                Assert.That(context.ListBox.ContainerFromIndex(2), Is.Null);
            });
        });
    }

    [Test]
    public void ScrollIntoView_UnrealizedIndex_BringsItemIntoViewportWithoutLeakingContainers()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var rows = Enumerable.Range(0, 120).Select(_ => new DynamicRowItem(30)).ToArray();
            using var context = CreateDataTarget(
                rows,
                estimatedItemHeight: 30,
                windowHeight: 240,
                cacheLength: 0.5,
                recycleHysteresisLength: 0);

            context.ScrollViewer.Offset = new Vector(0, 0);
            SettleLayout(context);

            context.ItemsControl.ScrollIntoView(80);
            SettleLayout(context);

            var targetContainer = context.ItemsControl.ContainerFromIndex(80);
            var targetY = targetContainer?.TranslatePoint(default, context.ScrollViewer)?.Y;
            Assert.Multiple(() =>
            {
                Assert.That(targetContainer, Is.Not.Null);
                Assert.That(targetY, Is.Not.Null);
                Assert.That(targetY, Is.InRange(-1.0, context.ScrollViewer.Viewport.Height + 1.0));
                Assert.That(context.ItemsControl.ContainerFromIndex(0), Is.Null);
            });
        });
    }

    private static DataTestContext CreateDataTarget(
        DynamicRowItem[] rows,
        double estimatedItemHeight,
        double windowHeight,
        double cacheLength = 1.0,
        double recycleHysteresisLength = 0.5)
    {
        var panel = new VariableHeightVirtualizingStackPanel
        {
            EstimatedItemHeight = estimatedItemHeight,
            CacheLength = cacheLength,
            RecycleHysteresisLength = recycleHysteresisLength,
        };
        var items = new ObservableCollection<DynamicRowItem>(rows);
        var presenter = new ItemsPresenter
        {
            [~ItemsPresenter.ItemsPanelProperty] = new TemplateBinding(ItemsPresenter.ItemsPanelProperty),
        };
        var scrollViewer = new ScrollViewer
        {
            Name = "PART_ScrollViewer",
            Content = presenter,
            Template = new FuncControlTemplate<ScrollViewer>((_, nameScope) =>
                new ScrollContentPresenter
                {
                    Name = "PART_ScrollContentPresenter",
                }.RegisterInNameScope(nameScope)),
        };
        var itemsControl = new TrackingItemsControl
        {
            ItemsSource = items,
            ItemsPanel = new FuncTemplate<Panel?>(() => panel),
            ItemTemplate = new FuncDataTemplate(
                typeof(DynamicRowItem),
                static (data, _) => data is DynamicRowItem row ? new DynamicHeightControl(row) : null),
            Template = new FuncControlTemplate<ItemsControl>((_, nameScope) =>
                scrollViewer.RegisterInNameScope(nameScope)),
        };
        var window = new Window
        {
            Width = 400,
            Height = windowHeight,
            Content = itemsControl,
            WindowDecorations = WindowDecorations.None,
        };
        window.Show();
        window.UpdateLayout();
        return new DataTestContext(window, panel, scrollViewer, itemsControl, items);
    }

    private static ListBoxTestContext CreateListBoxTarget(
        DynamicRowItem[] rows,
        double estimatedItemHeight,
        double windowHeight,
        bool stripItemChrome = false)
    {
        var panel = new VariableHeightVirtualizingStackPanel
        {
            EstimatedItemHeight = estimatedItemHeight,
            CacheLength = 0.5,
            RecycleHysteresisLength = 0,
        };
        var items = new ObservableCollection<DynamicRowItem>(rows);
        var listBox = new ListBox
        {
            ItemsSource = items,
            ItemsPanel = new FuncTemplate<Panel?>(() => panel),
            ItemTemplate = new FuncDataTemplate(
                typeof(DynamicRowItem),
                static (data, _) => data is DynamicRowItem row ? new DynamicHeightControl(row) : null),
        };
        if (stripItemChrome)
        {
            listBox.Padding = default;
            listBox.BorderThickness = default;
            listBox.Styles.Add(
                new Style(static x => x.OfType<ListBoxItem>())
                {
                    Setters =
                    {
                        new Setter(TemplatedControl.PaddingProperty, new Thickness(0)),
                        new Setter(Layoutable.MarginProperty, new Thickness(0)),
                        new Setter(Layoutable.MinHeightProperty, 0.0),
                    },
                });
        }

        ListBoxAssist.SetAlternateRows(listBox, true);
        var window = new Window
        {
            Width = 400,
            Height = windowHeight,
            Content = listBox,
            WindowDecorations = WindowDecorations.None,
        };
        window.Show();
        window.UpdateLayout();
        var scrollViewer = listBox.GetVisualDescendants().OfType<ScrollViewer>().First();
        return new ListBoxTestContext(window, panel, scrollViewer, listBox, items);
    }

    private static void SettleLayout(DataTestContext context)
    {
        for (var pass = 0; pass < 5; pass++)
        {
            context.Window.UpdateLayout();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static void SettleLayout(ListBoxTestContext context)
    {
        for (var pass = 0; pass < 5; pass++)
        {
            context.Window.UpdateLayout();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Dispatcher.UIThread.RunJobs();
        }
    }

    private sealed class DynamicRowItem(double initialHeight)
    {
        public double CurrentHeight { get; private set; } = initialHeight;

        public event Action? HeightChanged;

        public void SetHeight(double height)
        {
            CurrentHeight = height;
            HeightChanged?.Invoke();
        }
    }

    private sealed class DynamicHeightControl : Border
    {
        private readonly DynamicRowItem _row;

        public DynamicHeightControl(DynamicRowItem row)
        {
            _row = row;
            _row.HeightChanged += OnHeightChanged;
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            var width = double.IsFinite(availableSize.Width) ? availableSize.Width : 300;
            return new Size(width, _row.CurrentHeight);
        }

        private void OnHeightChanged() => InvalidateMeasure();
    }

    private sealed class TrackingItemsControl : ItemsControl
    {
        public int PrepareCount { get; private set; }

        public int ClearCount { get; private set; }

        protected override bool NeedsContainerOverride(object? item, int index, out object? recycleKey)
        {
            recycleKey = typeof(ContentPresenter);
            return true;
        }

        protected override Control CreateContainerForItemOverride(object? item, int index, object? recycleKey) =>
            new ContentPresenter();

        protected override void PrepareContainerForItemOverride(Control container, object? item, int index)
        {
            base.PrepareContainerForItemOverride(container, item, index);
            PrepareCount++;
        }

        protected override void ClearContainerForItemOverride(Control container)
        {
            ClearCount++;
            base.ClearContainerForItemOverride(container);
        }
    }

    private sealed class DataTestContext(
        Window window,
        VariableHeightVirtualizingStackPanel panel,
        ScrollViewer scrollViewer,
        TrackingItemsControl itemsControl,
        ObservableCollection<DynamicRowItem> items
    ) : IDisposable
    {
        public Window Window { get; } = window;

        public VariableHeightVirtualizingStackPanel Panel { get; } = panel;

        public ScrollViewer ScrollViewer { get; } = scrollViewer;

        public TrackingItemsControl ItemsControl { get; } = itemsControl;

        public ObservableCollection<DynamicRowItem> Items { get; } = items;

        public void Dispose() => Window.Close();
    }

    private sealed class ListBoxTestContext(
        Window window,
        VariableHeightVirtualizingStackPanel panel,
        ScrollViewer scrollViewer,
        ListBox listBox,
        ObservableCollection<DynamicRowItem> items
    ) : IDisposable
    {
        public Window Window { get; } = window;

        public VariableHeightVirtualizingStackPanel Panel { get; } = panel;

        public ScrollViewer ScrollViewer { get; } = scrollViewer;

        public ListBox ListBox { get; } = listBox;

        public ObservableCollection<DynamicRowItem> Items { get; } = items;

        public void Dispose() => Window.Close();
    }
}
