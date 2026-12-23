using Avalonia.Controls;
using Avalonia.Data;
using OpenDevTools.Avalonia.Common;
using OpenDevTools.Avalonia.Views;

namespace OpenDevTools.Avalonia.Tests.Views;

[TestFixture]
public class DevUserControlTests
{
    private sealed class SampleViewModel : ObservableObject
    {
        public string Title
        {
            get;
            set => SetProperty(ref field, value);
        } = string.Empty;
    }

    private sealed class ParentViewModel : ObservableObject
    {
        public SampleViewModel? Child
        {
            get;
            set => SetProperty(ref field, value);
        }
    }

    private sealed class SampleView : DevUserControl<SampleViewModel>
    {
        public int AttachCount { get; private set; }

        public int DetachCount { get; private set; }

        public int NotificationCount { get; private set; }

        protected override void OnViewModelAttached(SampleViewModel viewModel, CompositeDisposable subscriptions)
        {
            AttachCount++;
            subscriptions.SubscribePropertyChanged(viewModel, (_, _) => NotificationCount++);
        }

        protected override void OnViewModelDetached(SampleViewModel viewModel)
        {
            DetachCount++;
        }
    }

    [Test]
    public void LifecycleSubscriptions_OnlyActiveWhileAttachedToVisualTree()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var vm1 = new SampleViewModel();
            var vm2 = new SampleViewModel();
            var view = new SampleView { DataContext = vm1 };

            // Not attached yet — must not subscribe.
            vm1.Title = "before";
            Assert.That(view.AttachCount, Is.EqualTo(0));
            Assert.That(view.NotificationCount, Is.EqualTo(0));

            var window = new Window { Content = view };
            window.Show();
            try
            {
                Assert.That(view.AttachCount, Is.EqualTo(1));
                vm1.Title = "attached";
                Assert.That(view.NotificationCount, Is.EqualTo(1));

                // Switching DataContext detaches vm1 and attaches vm2.
                view.DataContext = vm2;
                Assert.That(view.DetachCount, Is.EqualTo(1));
                Assert.That(view.AttachCount, Is.EqualTo(2));

                vm1.Title = "stale";
                Assert.That(view.NotificationCount, Is.EqualTo(1));

                vm2.Title = "active";
                Assert.That(view.NotificationCount, Is.EqualTo(2));
            }
            finally
            {
                window.Close();
            }

            // Detached after Close — must not leak notifications.
            Assert.That(view.DetachCount, Is.EqualTo(2));
            vm2.Title = "after-close";
            Assert.That(vm2.Title, Is.EqualTo("after-close"));
            Assert.That(view.NotificationCount, Is.EqualTo(2));
        });
    }

    [Test]
    public void ViewModelProperty_ProjectsToContentWithoutClobberingHostDataContext()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var parentVm = new ParentViewModel();
            var vm1 = new SampleViewModel { Title = "first" };
            var vm2 = new SampleViewModel { Title = "second" };
            var titleBlock = new TextBlock();
            titleBlock.Bind(TextBlock.TextProperty, new Binding(nameof(SampleViewModel.Title)));

            var view = new SampleView { Content = titleBlock };
            view.Bind(DevUserControl<SampleViewModel>.ViewModelProperty, new Binding(nameof(ParentViewModel.Child)));

            var viewModelChangedCount = 0;
            view.PropertyChanged += (_, e) =>
            {
                if (e.Property == DevUserControl<SampleViewModel>.ViewModelProperty)
                {
                    viewModelChangedCount++;
                }
            };

            var host = new Panel { DataContext = parentVm };
            host.Children.Add(view);

            var window = new Window { Content = host };
            window.Show();
            try
            {
                // When Child starts null, host DataContext stays ParentViewModel while Content DataContext is isolated as null.
                Assert.That(view.DataContext, Is.SameAs(parentVm));
                Assert.That(view.ViewModel, Is.Null);
                Assert.That(titleBlock.DataContext, Is.Null);
                Assert.That(titleBlock.Text, Is.Null);
                Assert.That(view.AttachCount, Is.EqualTo(0));
                Assert.That(view.DetachCount, Is.EqualTo(0));

                // null -> vm1
                parentVm.Child = vm1;
                Assert.That(view.DataContext, Is.SameAs(parentVm));
                Assert.That(view.ViewModel, Is.SameAs(vm1));
                Assert.That(titleBlock.DataContext, Is.SameAs(vm1));
                Assert.That(titleBlock.Text, Is.EqualTo("first"));
                Assert.That(viewModelChangedCount, Is.EqualTo(1));
                Assert.That(view.AttachCount, Is.EqualTo(1));
                Assert.That(view.DetachCount, Is.EqualTo(0));

                // vm1 -> vm2
                parentVm.Child = vm2;
                Assert.That(view.DataContext, Is.SameAs(parentVm));
                Assert.That(view.ViewModel, Is.SameAs(vm2));
                Assert.That(titleBlock.DataContext, Is.SameAs(vm2));
                Assert.That(titleBlock.Text, Is.EqualTo("second"));
                Assert.That(viewModelChangedCount, Is.EqualTo(2));
                Assert.That(view.AttachCount, Is.EqualTo(2));
                Assert.That(view.DetachCount, Is.EqualTo(1));

                vm1.Title = "stale";
                Assert.That(view.NotificationCount, Is.EqualTo(0));
                vm2.Title = "updated";
                Assert.That(view.NotificationCount, Is.EqualTo(1));
                Assert.That(titleBlock.Text, Is.EqualTo("updated"));

                // vm2 -> null
                parentVm.Child = null;
                Assert.That(view.DataContext, Is.SameAs(parentVm));
                Assert.That(view.ViewModel, Is.Null);
                Assert.That(titleBlock.DataContext, Is.Null);
                Assert.That(titleBlock.Text, Is.Null);
                Assert.That(viewModelChangedCount, Is.EqualTo(3));
                Assert.That(view.AttachCount, Is.EqualTo(2));
                Assert.That(view.DetachCount, Is.EqualTo(2));
            }
            finally
            {
                window.Close();
            }
        });
    }
}
