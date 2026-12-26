using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Input;
using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Inspection.Properties;
using OpenDevTools.Avalonia.Inspection.Styles;
using OpenDevTools.Avalonia.Services.SourceMapping;

namespace OpenDevTools.Avalonia.Tests.Inspection;

[TestFixture]
public class ElementStylesAndLayoutTests
{
    [Test]
    public void AddAndRemoveClass_UpdatesTargetControlClassesAndSynchronizes()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var button = new Button { Content = "Btn" };
            using var vm = new ElementStylesViewModel(
                button,
                new XamlSourceInfoLocator(),
                clipboardProvider: null,
                _ => { });

            vm.NewClassName = "primary";
            vm.AddClass();

            Assert.That(button.Classes.Contains("primary"), Is.True);
            Assert.That(vm.Classes.Any(c => c.Name == "primary"), Is.True);

            vm.RemoveClass("primary");
            Assert.That(button.Classes.Contains("primary"), Is.False);
            Assert.That(vm.Classes.Any(c => c.Name == "primary"), Is.False);
        });
    }

    [Test]
    public void TogglePseudoClass_UpdatesTargetControlPseudoClasses()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var button = new Button { Content = "Btn" };
            using var vm = new ElementStylesViewModel(
                button,
                new XamlSourceInfoLocator(),
                clipboardProvider: null,
                _ => { });

            var pointerOver = vm.PseudoClasses.FirstOrDefault(p => p.Name == ":pointerover");
            Assert.That(pointerOver, Is.Not.Null);
            if (pointerOver is null)
            {
                return;
            }

            pointerOver.IsActive = true;
            Assert.That(button.Classes.Contains(":pointerover"), Is.True);

            pointerOver.IsActive = false;
            Assert.That(button.Classes.Contains(":pointerover"), Is.False);
        });
    }

    [Test]
    public void LayoutViewModel_WhenMarginUpdated_AppliesToTargetControl()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var border = new Border
            {
                Margin = new Thickness(4),
                Padding = new Thickness(8),
                BorderThickness = new Thickness(1),
            };
            using var vm = new ElementLayoutViewModel(border);

            Assert.That(vm.MarginThickness, Is.EqualTo(new Thickness(4)));
            Assert.That(vm.HasPadding, Is.True);
            Assert.That(vm.HasBorder, Is.True);

            vm.MarginThickness = new Thickness(10, 12, 10, 12);
            Assert.That(border.Margin, Is.EqualTo(new Thickness(10, 12, 10, 12)));
        });
    }

    [Test]
    public void EditingNewClassName_ClearsValidationError()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var button = new Button { Content = "Btn" };
            using var vm = new ElementStylesViewModel(
                button,
                new XamlSourceInfoLocator(),
                clipboardProvider: null,
                _ => { });

            vm.AddClass();
            Assert.That(vm.HasClassEditError, Is.True);

            vm.NewClassName = "a";
            Assert.That(vm.HasClassEditError, Is.False);
        });
    }

    [Test]
    public void CommitTextBox_NumericStep_IncrementsAndCommitsOnUpKey()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var box = new CommitTextBox
            {
                CommittedText = "10",
                IsNumericStepEnabled = true,
            };
            var window = new Window { Content = box };
            window.Show();

            try
            {
                box.Focus();
                window.KeyPress(Key.Up, RawInputModifiers.None, PhysicalKey.ArrowUp, null);
                Assert.That(box.CommittedText, Is.EqualTo("11"));

                window.KeyPress(Key.Up, RawInputModifiers.Shift, PhysicalKey.ArrowUp, null);
                Assert.That(box.CommittedText, Is.EqualTo("21"));
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void ElementLayoutViewModel_SupportsContentPresenterAndRecordsMutations()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var presenter = new ContentPresenter
            {
                Padding = new Thickness(4),
                BorderThickness = new Thickness(1),
            };
            var recorder = new InMemoryPropertyMutationRecorder();
            using var vm = new ElementLayoutViewModel(presenter, recorder);

            Assert.Multiple(() =>
            {
                Assert.That(vm.HasPadding, Is.True);
                Assert.That(vm.HasBorder, Is.True);
                Assert.That(vm.PaddingThickness, Is.EqualTo(new Thickness(4)));
                Assert.That(vm.BorderThickness, Is.EqualTo(new Thickness(1)));
            });

            vm.PaddingThickness = new Thickness(12);
            vm.BorderThickness = new Thickness(3);

            Assert.Multiple(() =>
            {
                Assert.That(presenter.Padding, Is.EqualTo(new Thickness(12)));
                Assert.That(presenter.BorderThickness, Is.EqualTo(new Thickness(3)));
                Assert.That(recorder.Records, Has.Count.EqualTo(2));
            });
        });
    }

    [Test]
    public void ElementLayoutViewModel_SyncsZIndexAndClipToBoundsChanges()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var border = new Border();
            using var vm = new ElementLayoutViewModel(border);

            border.ZIndex = 7;
            border.ClipToBounds = true;

            Assert.Multiple(() =>
            {
                Assert.That(vm.ZIndex, Is.EqualTo(7));
                Assert.That(vm.ClipToBounds, Is.True);
            });
        });
    }
}