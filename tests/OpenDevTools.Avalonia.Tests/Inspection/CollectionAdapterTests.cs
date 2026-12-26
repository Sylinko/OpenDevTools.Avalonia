using System.Collections;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using Avalonia.Collections;
using OpenDevTools.Avalonia.Inspection.Properties;
using OpenDevTools.Avalonia.Inspection.Properties.Collections;
using OpenDevTools.Avalonia.Views.Elements.Properties.Editors;

namespace OpenDevTools.Avalonia.Tests.Inspection;

[TestFixture]
public class CollectionAdapterTests
{
    private static PropertiesExplorerViewModel CreateExplorer(object target, string label)
    {
        return new PropertiesExplorerViewModel(
            target,
            label,
            DefaultPropertyEditorRegistry.Create(),
            NullPropertyMutationRecorder.Instance,
            [],
            () => false);
    }

    [Test]
    public void ArrayAdapter_MarksFixedSize_AllowsInPlaceEdit_DisablesAddRemove()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            int[] values = [10, 20, 30];
            using var explorer = CreateExplorer(values, "Numbers");
            var pane = explorer.NavigationFrames[0];

            Assert.Multiple(() =>
            {
                Assert.That(pane.CollectionAdapter?.Kind, Is.EqualTo(CollectionKind.Indexed));
                Assert.That(pane.ShowFixedSizeBadge, Is.True);
                Assert.That(pane.ShowReadOnlyBadge, Is.False);
                Assert.That(pane.CanAddItem, Is.False);
                Assert.That(pane.IsReadOnlyCollection, Is.False);
                Assert.That(pane.VisibleEntries, Has.Count.EqualTo(3));
                Assert.That(pane.VisibleEntries[0].CanRemove, Is.False);
                Assert.That(pane.VisibleEntries[0].IsReorderable, Is.False);
            });

            var ok = pane.VisibleEntries[0].TrySetValue(99, out var error);
            Assert.Multiple(() =>
            {
                Assert.That(ok, Is.True, error);
                Assert.That(values[0], Is.EqualTo(99));
            });
        });
    }

    [Test]
    public void HashSetAdapter_IsUnorderedSingleColumn_RejectsDuplicates_AndRemoves()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var set = new HashSet<string> { "Alpha", "Beta" };
            using var explorer = CreateExplorer(set, "Tags");
            var pane = explorer.NavigationFrames[0];

            Assert.Multiple(() =>
            {
                Assert.That(pane.CollectionAdapter?.Kind, Is.EqualTo(CollectionKind.Set));
                Assert.That(pane.ShowUnorderedBadge, Is.True);
                Assert.That(pane.IsSingleColumnElements, Is.True);
                Assert.That(pane.CanAddItem, Is.True);
                Assert.That(pane.VisibleEntries.All(e => !e.ShowKeyColumn), Is.True);
                Assert.That(pane.VisibleEntries.All(e => !e.IsReorderable), Is.True);
            });

            pane.NewItemText = "Gamma";
            Assert.That(pane.TryAddItem(), Is.True);
            Assert.That(set.Contains("Gamma"), Is.True);

            pane.NewItemText = "Alpha";
            Assert.Multiple(() =>
            {
                Assert.That(pane.TryAddItem(), Is.False);
                Assert.That(pane.HasMutationError, Is.True);
            });

            var betaEntry = pane.VisibleEntries.First(e => Equals(e.Value, "Beta"));
            Assert.Multiple(() =>
            {
                Assert.That(betaEntry.CanRemove, Is.True);
                Assert.That(betaEntry.RemoveItemCommand.CanExecute(null), Is.True);
            });
            betaEntry.RemoveItemCommand.Execute(null);
            Assert.That(set.Contains("Beta"), Is.False);
        });
    }

    [Test]
    public void GenericDictionaryAdapter_SupportsIntKeys_EditRemove_AndPathResolution()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var dict = new Dictionary<int, string> { [7] = "seven" };
            var holder = new { Lookup = dict };
            using var explorer = CreateExplorer(holder, "Root");
            Assert.That(PropertyPathResolver.TryResolve(holder, "Root", "Lookup[7]", out var chain, out var resolveError), Is.True, resolveError);
            Assert.That(chain[^1].Target, Is.EqualTo("seven"));

            using var dictExplorer = CreateExplorer(dict, "Lookup");
            var pane = dictExplorer.NavigationFrames[0];

            Assert.Multiple(() =>
            {
                Assert.That(pane.CollectionAdapter?.Kind, Is.EqualTo(CollectionKind.Map));
                Assert.That(pane.KeyType, Is.EqualTo(typeof(int)));
                Assert.That(pane.ElementType, Is.EqualTo(typeof(string)));
                Assert.That(pane.CanAddItem, Is.True);
                Assert.That(pane.ElementsTabLabel, Is.EqualTo("Entries"));
            });

            pane.NewDictionaryKeyText = "42";
            pane.NewItemText = "answer";
            Assert.That(pane.TryAddItem(), Is.True);
            Assert.That(dict[42], Is.EqualTo("answer"));

            var entry42 = pane.VisibleEntries.First(e => e.Name == "42");
            Assert.That(entry42.TrySetValue("updated", out var err), Is.True, err);
            Assert.That(dict[42], Is.EqualTo("updated"));

            entry42.RemoveItemCommand.Execute(null);
            Assert.That(dict.ContainsKey(42), Is.False);
        });
    }

    [Test]
    public void ReadOnlyListAndDictionary_ExposeAccurateCapabilities()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var roList = new ReadOnlyCollection<string>(["One", "Two"]);
            using var listExplorer = CreateExplorer(roList, "List");
            var listPane = listExplorer.NavigationFrames[0];
            Assert.Multiple(() =>
            {
                Assert.That(listPane.CollectionAdapter?.Kind, Is.EqualTo(CollectionKind.Indexed));
                Assert.That(listPane.IsReadOnlyCollection, Is.True);
                Assert.That(listPane.ShowReadOnlyBadge, Is.True);
                Assert.That(listPane.CanAddItem, Is.False);
                Assert.That(listPane.VisibleEntries, Has.Count.EqualTo(2));
            });

            IReadOnlyDictionary<string, int> roDict = new ReadOnlyDictionary<string, int>(new Dictionary<string, int> { ["a"] = 1 });
            using var dictExplorer = CreateExplorer(roDict, "Dict");
            var dictPane = dictExplorer.NavigationFrames[0];
            Assert.Multiple(() =>
            {
                Assert.That(dictPane.CollectionAdapter?.Kind, Is.EqualTo(CollectionKind.Map));
                Assert.That(dictPane.IsReadOnlyCollection, Is.True);
                Assert.That(dictPane.ShowReadOnlyBadge, Is.True);
                Assert.That(dictPane.CanAddItem, Is.False);
                Assert.That(dictPane.VisibleEntries[0].Value, Is.EqualTo(1));
            });
        });
    }

    [Test]
    public void QueueAndStack_AreEvaluatedImmediately_NotDeferred()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var queue = new Queue<string>(["first", "second"]);
            using var queueExplorer = CreateExplorer(queue, "Queue");
            var queuePane = queueExplorer.NavigationFrames[0];
            Assert.Multiple(() =>
            {
                Assert.That(queuePane.CollectionAdapter?.Kind, Is.EqualTo(CollectionKind.Set));
                Assert.That(queuePane.ShowDeferredEvaluatePrompt, Is.False);
                Assert.That(queuePane.ShowReadOnlyBadge, Is.True);
                Assert.That(queuePane.VisibleEntries, Has.Count.EqualTo(2));
            });

            var stack = new Stack<int>([1, 2, 3]);
            using var stackExplorer = CreateExplorer(stack, "Stack");
            var stackPane = stackExplorer.NavigationFrames[0];
            Assert.Multiple(() =>
            {
                Assert.That(stackPane.CollectionAdapter?.Kind, Is.EqualTo(CollectionKind.Set));
                Assert.That(stackPane.ShowDeferredEvaluatePrompt, Is.False);
                Assert.That(stackPane.VisibleEntries, Has.Count.EqualTo(3));
            });
        });
    }

    [Test]
    public void DeferredEnumerable_DoesNotEnumerateUntilEvaluate_AndPaginatesLazily()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var yieldedCount = 0;

            IEnumerable<int> Sequence()
            {
                for (var i = 0; i < 250; i++)
                {
                    yieldedCount++;
                    yield return i;
                }
            }

            using var explorer = CreateExplorer(Sequence(), "Deferred");
            var pane = explorer.NavigationFrames[0];

            Assert.Multiple(() =>
            {
                Assert.That(pane.CollectionAdapter?.Kind, Is.EqualTo(CollectionKind.Deferred));
                Assert.That(pane.ShowDeferredEvaluatePrompt, Is.True);
                Assert.That(pane.ElementsTabCountText, Is.EqualTo("?"));
                Assert.That(yieldedCount, Is.EqualTo(0));
            });

            pane.EvaluateDeferredCommand.Execute(null);
            Assert.Multiple(() =>
            {
                Assert.That(pane.ShowDeferredEvaluatePrompt, Is.False);
                Assert.That(pane.VisibleEntries, Has.Count.EqualTo(100));
                Assert.That(pane.HasMoreItems, Is.True);
                Assert.That(yieldedCount, Is.EqualTo(101));
            });

            pane.LoadMoreItemsCommand.Execute(null);
            Assert.Multiple(() =>
            {
                Assert.That(pane.VisibleEntries, Has.Count.EqualTo(200));
                Assert.That(yieldedCount, Is.EqualTo(201));
            });

            pane.ReEvaluateDeferredCommand.Execute(null);
            Assert.Multiple(() =>
            {
                Assert.That(pane.VisibleEntries, Has.Count.EqualTo(100));
                Assert.That(yieldedCount, Is.EqualTo(302));
            });
        });
    }

    [Test]
    public void LargeList_PaginatesAt200_SupportsLoadMoreAndLoadAll()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var list = Enumerable.Range(0, 500).ToList();
            using var explorer = CreateExplorer(list, "LargeList");
            var pane = explorer.NavigationFrames[0];

            Assert.Multiple(() =>
            {
                Assert.That(pane.VisibleEntries, Has.Count.EqualTo(200));
                Assert.That(pane.HasMoreItems, Is.True);
                Assert.That(pane.CanLoadAllItems, Is.True);
                Assert.That(pane.PaginationStatusText, Is.EqualTo("Showing 200 of 500"));
            });

            pane.LoadMoreItemsCommand.Execute(null);
            Assert.Multiple(() =>
            {
                Assert.That(pane.VisibleEntries, Has.Count.EqualTo(400));
                Assert.That(pane.PaginationStatusText, Is.EqualTo("Showing 400 of 500"));
            });

            pane.LoadAllItemsCommand.Execute(null);
            Assert.Multiple(() =>
            {
                Assert.That(pane.VisibleEntries, Has.Count.EqualTo(500));
                Assert.That(pane.HasMoreItems, Is.False);
            });
        });
    }

    [Test]
    public void MultiDimensionalAndNonZeroLowerBoundArrays_SupportCoordinatesEditAndPath()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var matrix = new int[2, 3]
            {
                { 10, 20, 30 },
                { 40, 50, 60 },
            };
            var holder = new { Matrix = matrix };
            Assert.That(PropertyPathResolver.TryResolve(holder, "Root", "Matrix[1, 2]", out var chain, out var pathError), Is.True, pathError);
            Assert.That(chain[^1].Target, Is.EqualTo(60));

            using var explorer = CreateExplorer(matrix, "Matrix");
            var pane = explorer.NavigationFrames[0];

            Assert.Multiple(() =>
            {
                Assert.That(pane.CollectionAdapter?.Kind, Is.EqualTo(CollectionKind.Indexed));
                Assert.That(pane.ShowFixedSizeBadge, Is.True);
                Assert.That(pane.VisibleEntries, Has.Count.EqualTo(6));
                Assert.That(pane.VisibleEntries[0].Name, Is.EqualTo("[0, 0]"));
                Assert.That(pane.VisibleEntries[5].Name, Is.EqualTo("[1, 2]"));
                Assert.That(pane.VisibleEntries[5].Value, Is.EqualTo(60));
                Assert.That(pane.VisibleEntries[0].CanRemove, Is.False);
                Assert.That(pane.VisibleEntries[0].IsReorderable, Is.False);
            });

            Assert.That(pane.VisibleEntries[5].TrySetValue("99", out var editError), Is.True, editError);
            Assert.Multiple(() =>
            {
                Assert.That(matrix[1, 2], Is.EqualTo(99));
                Assert.That(pane.VisibleEntries[5].Value, Is.EqualTo(99));
                Assert.That(pane.VisibleEntries[5].TrySetValue(null, out _), Is.False);
            });

            var oneBased = Array.CreateInstance(typeof(int), [3], [1]);
            oneBased.SetValue(11, 1);
            oneBased.SetValue(22, 2);
            oneBased.SetValue(33, 3);
            using var oneBasedExplorer = CreateExplorer(oneBased, "OneBased");
            var oneBasedPane = oneBasedExplorer.NavigationFrames[0];
            Assert.Multiple(() =>
            {
                Assert.That(oneBasedPane.VisibleEntries.Select(e => e.Name), Is.EqualTo(new[] { "[1]", "[2]", "[3]" }));
                Assert.That(oneBasedPane.VisibleEntries[0].Value, Is.EqualTo(11));
                Assert.That(oneBasedPane.VisibleEntries[2].TrySetValue(44, out _), Is.True);
                Assert.That(oneBased.GetValue(3), Is.EqualTo(44));
            });

            var oneBasedHolder = new { OneBased = oneBased };
            Assert.That(PropertyPathResolver.TryResolve(oneBasedHolder, "Root", "OneBased[3]", out var oneBasedChain, out var obErr), Is.True, obErr);
            Assert.That(oneBasedChain[^1].Target, Is.EqualTo(44));
        });
    }

    [Test]
    public void ArrayAdapter_RejectsNullForValueType_AndConvertsString()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            int[] values = [1, 2];
            using var explorer = CreateExplorer(values, "Ints");
            var entry = explorer.NavigationFrames[0].VisibleEntries[0];

            Assert.Multiple(() =>
            {
                Assert.That(entry.TrySetValue(null, out _), Is.False);
                Assert.That(values[0], Is.EqualTo(1));
                Assert.That(entry.TrySetValue("42", out var err), Is.True, err);
                Assert.That(values[0], Is.EqualTo(42));
            });
        });
    }

    [Test]
    public void Dictionary_RejectsDuplicates_RemoveReportsMissing_AndHashSetRemovesNull()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var dict = new Dictionary<string, int> { ["a"] = 1 };
            using var dictAdapter = CollectionAdapterRegistry.TryCreate(dict);
            Assert.That(dictAdapter, Is.Not.Null);
            if (dictAdapter is not null)
            {
                Assert.Multiple(() =>
                {
                    Assert.That(dictAdapter.TryAdd("a", 2, out _, out _), Is.False);
                    Assert.That(dict["a"], Is.EqualTo(1));
                    Assert.That(dictAdapter.TryRemove("missing", out _, out _), Is.False);
                    Assert.That(dictAdapter.TryRemove("a", out var removed, out var remErr), Is.True, remErr);
                    Assert.That(removed, Is.EqualTo(1));
                });
            }

            var set = new HashSet<string?> { "x", null };
            using var setExplorer = CreateExplorer(set, "NullableSet");
            var setPane = setExplorer.NavigationFrames[0];
            var nullEntry = setPane.VisibleEntries.Single(e => e.Value is null);
            Assert.That(nullEntry.CanRemove, Is.True);
            nullEntry.RemoveItemCommand.Execute(null);
            Assert.That(set.Contains(null), Is.False);
        });
    }

    [Test]
    public void DeferredEnumerable_HandlesThrowingSources_Dispose_AndMaxCountOverflow()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var shouldThrowGetEnum = true;
            var throwingSeq = new ThrowingEnumerable(() => shouldThrowGetEnum);
            using var adapter = CollectionAdapterRegistry.TryCreate(throwingSeq);
            Assert.That(adapter, Is.Not.Null);
            if (adapter is not null)
            {
                Assert.Throws<InvalidOperationException>(() => adapter.Evaluate(10));
                Assert.That(adapter.IsEvaluated, Is.False);

                shouldThrowGetEnum = false;
                Assert.Throws<InvalidOperationException>(() => adapter.Evaluate(10));
                Assert.That(adapter.ReadPage(10).HasMore, Is.False);
            }

            using var okAdapter = CollectionAdapterRegistry.TryCreate(Enumerable.Range(0, 3).Select(i => i));
            Assert.That(okAdapter, Is.Not.Null);
            if (okAdapter is not null)
            {
                okAdapter.Evaluate(1);
                var maxPage = okAdapter.ReadPage(int.MaxValue);
                Assert.That(maxPage.Items, Has.Count.EqualTo(3));
                Assert.That(maxPage.HasMore, Is.False);

                okAdapter.Dispose();
                Assert.That(okAdapter.ReadPage(10).HasMore, Is.False);
            }
        });
    }

    [Test]
    public void DefaultImmutableArray_ExplicitReadOnlyCollection_AndReadOnlyListWrapper_WorkCleanly()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            ImmutableArray<int> defaultArr = default;
            using var immExplorer = CreateExplorer(defaultArr, "DefaultImm");
            Assert.Multiple(() =>
            {
                Assert.That(immExplorer.NavigationFrames[0].CollectionAdapter?.Count, Is.EqualTo(0));
                Assert.That(immExplorer.NavigationFrames[0].VisibleEntries, Is.Empty);
            });

            var explicitRo = new ExplicitReadOnlyCollection<string>(["one", "two", "three"]);
            using var explicitAdapter = CollectionAdapterRegistry.TryCreate(explicitRo);
            Assert.That(explicitAdapter?.Count, Is.EqualTo(3));

            var roListWrapper = new ReadOnlyListAndCollection<int>([10, 20]);
            using var wrapperAdapter = CollectionAdapterRegistry.TryCreate(roListWrapper);
            Assert.That(wrapperAdapter?.Kind, Is.EqualTo(CollectionKind.Indexed));
        });
    }

    [Test]
    public void ObservableCollectionAndAvaloniaList_TryMove_RaisesSingleMoveNotification()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var oc = new ObservableCollection<string>(["a", "b", "c"]);
            var ocActions = new List<NotifyCollectionChangedAction>();
            oc.CollectionChanged += (_, e) => ocActions.Add(e.Action);
            using var ocAdapter = CollectionAdapterRegistry.TryCreate(oc);
            string? ocErr = null;
            Assert.That(ocAdapter?.TryMove(0, 2, out ocErr), Is.True, ocErr);
            Assert.That(ocActions, Is.EqualTo(new[] { NotifyCollectionChangedAction.Move }));

            var al = new AvaloniaList<string>(["a", "b", "c"]);
            var alActions = new List<NotifyCollectionChangedAction>();
            al.CollectionChanged += (_, e) => alActions.Add(e.Action);
            using var alAdapter = CollectionAdapterRegistry.TryCreate(al);
            string? alErr = null;
            Assert.That(alAdapter?.TryMove(2, 0, out alErr), Is.True, alErr);
            Assert.That(alActions, Is.EqualTo(new[] { NotifyCollectionChangedAction.Move }));
        });
    }

    private sealed class ThrowingEnumerable(Func<bool> throwInGetEnumerator) : IEnumerable<int>
    {
        public IEnumerator<int> GetEnumerator()
        {
            if (throwInGetEnumerator())
            {
                throw new InvalidOperationException("GetEnumerator failed.");
            }

            return YieldThenThrow().GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        private static IEnumerable<int> YieldThenThrow()
        {
            yield return 1;
            throw new InvalidOperationException("MoveNext failed.");
        }
    }

    private sealed class ExplicitReadOnlyCollection<T>(IReadOnlyList<T> items) : IReadOnlyCollection<T>
    {
        int IReadOnlyCollection<T>.Count => items.Count;

        public IEnumerator<T> GetEnumerator() => items.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class ReadOnlyListAndCollection<T>(IList<T> items) : IReadOnlyList<T>, ICollection<T>
    {
        public T this[int index] => items[index];

        public int Count => items.Count;

        public bool IsReadOnly => true;

        public void Add(T item) => throw new NotSupportedException();

        public void Clear() => throw new NotSupportedException();

        public bool Contains(T item) => items.Contains(item);

        public void CopyTo(T[] array, int arrayIndex) => items.CopyTo(array, arrayIndex);

        public IEnumerator<T> GetEnumerator() => items.GetEnumerator();

        public bool Remove(T item) => throw new NotSupportedException();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
