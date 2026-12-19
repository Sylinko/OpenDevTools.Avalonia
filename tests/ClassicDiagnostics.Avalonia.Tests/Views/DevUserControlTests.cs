using Avalonia.Controls;
using ClassicDiagnostics.Avalonia.Common;
using ClassicDiagnostics.Avalonia.Views;

namespace ClassicDiagnostics.Avalonia.Tests.Views;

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
}
