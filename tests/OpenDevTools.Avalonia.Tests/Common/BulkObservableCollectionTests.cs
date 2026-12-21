using System.Collections.Specialized;
using Avalonia.Controls;
using Avalonia.Threading;
using OpenDevTools.Avalonia.Common;

namespace OpenDevTools.Avalonia.Tests.Common;

[TestFixture]
public class BulkObservableCollectionTests
{
    [Test]
    public void AddRange_And_RemoveFirst_AlwaysEmitSingleMultiItemNotifications_AndReplaceAllEmitsSingleReset()
    {
        var collection = new BulkObservableCollection<int>();
        var events = new List<NotifyCollectionChangedEventArgs>();
        collection.CollectionChanged += (_, e) => events.Add(e);

        var initialBatch = Enumerable.Range(1, 400).ToList();
        collection.AddRange(initialBatch);

        Assert.That(events, Has.Count.EqualTo(1));
        Assert.Multiple(() =>
        {
            Assert.That(events[0].Action, Is.EqualTo(NotifyCollectionChangedAction.Add));
            Assert.That(events[0].NewStartingIndex, Is.EqualTo(0));
            Assert.That(events[0].NewItems?.Count, Is.EqualTo(400));
            Assert.That(collection.Count, Is.EqualTo(400));
        });

        events.Clear();
        collection.RemoveFirst(50);

        Assert.That(events, Has.Count.EqualTo(1));
        Assert.Multiple(() =>
        {
            Assert.That(events[0].Action, Is.EqualTo(NotifyCollectionChangedAction.Remove));
            Assert.That(events[0].OldStartingIndex, Is.EqualTo(0));
            Assert.That(events[0].OldItems?.Count, Is.EqualTo(50));
            Assert.That(events[0].OldItems?[0], Is.EqualTo(1));
            Assert.That(events[0].OldItems?[49], Is.EqualTo(50));
            Assert.That(collection.Count, Is.EqualTo(350));
            Assert.That(collection[0], Is.EqualTo(51));
        });

        events.Clear();
        collection.ReplaceAll([900, 901, 902]);

        Assert.That(events, Has.Count.EqualTo(1));
        Assert.Multiple(() =>
        {
            Assert.That(events[0].Action, Is.EqualTo(NotifyCollectionChangedAction.Reset));
            Assert.That(collection, Is.EqualTo(new[] { 900, 901, 902 }));
        });
    }

    [Test]
    public void CircularDeque_SupportsWrapAround_ShorterSideRemoveRange_Insert_Replace_AndCopyTo()
    {
        var collection = new BulkObservableCollection<int>();
        collection.AddRange(Enumerable.Range(0, 8).ToList());
        // Advance head and append to force physical wrap-around in the power-of-two buffer.
        collection.RemoveFirst(5);
        collection.AddRange([8, 9, 10, 11, 12]);
        Assert.That(collection, Is.EqualTo(new[] { 5, 6, 7, 8, 9, 10, 11, 12 }));

        // RemoveRange with shorter left side: removes [7, 8] while keeping [5, 6] ahead.
        var events = new List<NotifyCollectionChangedEventArgs>();
        collection.CollectionChanged += (_, e) => events.Add(e);
        collection.RemoveRange(2, 2);
        Assert.That(events, Has.Count.EqualTo(1));
        Assert.Multiple(() =>
        {
            Assert.That(events[0].Action, Is.EqualTo(NotifyCollectionChangedAction.Remove));
            Assert.That(events[0].OldStartingIndex, Is.EqualTo(2));
            Assert.That(events[0].OldItems?.Cast<int>(), Is.EqualTo(new[] { 7, 8 }));
            Assert.That(collection, Is.EqualTo(new[] { 5, 6, 9, 10, 11, 12 }));
        });

        // RemoveRange with shorter right side: removes [10, 11].
        events.Clear();
        collection.RemoveRange(3, 2);
        Assert.That(events, Has.Count.EqualTo(1));
        Assert.That(collection, Is.EqualTo(new[] { 5, 6, 9, 12 }));

        // Insert near head, Insert near tail, Replace, RemoveAt, and wrapped CopyTo.
        collection.Insert(0, 1);
        collection.Insert(2, 7);
        collection.Insert(collection.Count, 20);
        collection[1] = 50;
        collection.RemoveAt(3);
        Assert.That(collection, Is.EqualTo(new[] { 1, 50, 7, 9, 12, 20 }));

        var copy = new int[collection.Count + 2];
        collection.CopyTo(copy, 1);
        Assert.That(copy, Is.EqualTo(new[] { 0, 1, 50, 7, 9, 12, 20, 0 }));
    }

    [Test]
    public void VirtualizingListBox_PreservesRealizedTailContainerAndSelection_AcrossLargeAddRangeAndRemoveFirst()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var items = new BulkObservableCollection<string>();
            items.ReplaceAll(Enumerable.Range(0, 120).Select(static i => $"item-{i}").ToList());

            var listBox = new ListBox
            {
                Width = 300,
                Height = 200,
                ItemsSource = items,
            };
            var window = new Window { Width = 320, Height = 220, Content = listBox };
            window.Show();
            try
            {
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                var targetItem = items[110];
                listBox.SelectedItem = targetItem;
                listBox.ScrollIntoView(targetItem);
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                var containerBefore = listBox.ContainerFromItem(targetItem);
                Assert.That(containerBefore, Is.Not.Null);

                var selectionChangedCount = 0;
                listBox.SelectionChanged += (_, _) => selectionChangedCount++;

                // Append 400 items after the viewport: must stay O(1) without recycling visible tail container.
                items.AddRange(Enumerable.Range(120, 400).Select(static i => $"item-{i}").ToList());
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                Assert.Multiple(() =>
                {
                    Assert.That(listBox.SelectedItem, Is.EqualTo(targetItem));
                    Assert.That(listBox.ContainerFromItem(targetItem), Is.SameAs(containerBefore));
                    Assert.That(selectionChangedCount, Is.Zero);
                });

                // Remove 50 items before the viewport: SelectionModel must shift SelectedIndex cleanly
                // without firing SelectionChanged/reset (unlike NotifyCollectionChangedAction.Reset).
                items.RemoveFirst(50);
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                Assert.Multiple(() =>
                {
                    Assert.That(listBox.SelectedItem, Is.EqualTo(targetItem));
                    Assert.That(listBox.SelectedIndex, Is.EqualTo(60));
                    Assert.That(selectionChangedCount, Is.Zero);
                });

                // RemoveRange(5, 50) after 5 pinned earlier entries shifts SelectedIndex to 10 cleanly.
                items.RemoveRange(5, 50);
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                Assert.Multiple(() =>
                {
                    Assert.That(listBox.SelectedItem, Is.EqualTo(targetItem));
                    Assert.That(listBox.SelectedIndex, Is.EqualTo(10));
                    Assert.That(selectionChangedCount, Is.Zero);
                });
            }
            finally
            {
                window.Close();
            }
        });
    }
}
