using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Styling;
using Avalonia.Threading;
using OpenDevTools.Avalonia.Inspection.Properties;
using OpenDevTools.Avalonia.Inspection.Styles;
using OpenDevTools.Avalonia.Services.Changes;
using OpenDevTools.Avalonia.Services.Events;
using OpenDevTools.Avalonia.Services.SourceMapping;
using OpenDevTools.Avalonia.Views.Elements.Properties.Editors;

namespace OpenDevTools.Avalonia.Tests.Services;

[TestFixture]
public class Wave1RegressionTests
{
    [Test]
    public void EventPayloadFormatter_RedactsPasswordBoxTextInputAndCharacters()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var passwordBox = new TextBox { PasswordChar = '•' };
            var normalBox = new TextBox();

            var pwdText = EventPayloadFormatter.Extract(new TextInputEventArgs { Text = "secret123" }, passwordBox);
            var pwdKey = EventPayloadFormatter.Extract(new KeyEventArgs { Key = Key.S }, passwordBox);
            var pwdTab = EventPayloadFormatter.Extract(new KeyEventArgs { Key = Key.Tab }, passwordBox);
            var normalText = EventPayloadFormatter.Extract(new TextInputEventArgs { Text = "hello" }, normalBox);

            Assert.Multiple(() =>
            {
                Assert.That(pwdText.Summary, Is.EqualTo("<redacted>"));
                Assert.That(pwdKey.Summary, Is.EqualTo("<redacted>"));
                Assert.That(pwdTab.Summary, Is.EqualTo("Tab"));
                Assert.That(normalText.Summary, Is.EqualTo("\"hello\""));
            });
        });
    }

    [Test]
    public void ClosingDevToolsWindow_ResetsPopupFreezeClockAndPickerState()
    {
        AvaloniaTestFixture.RunWithSession(session =>
        {
            var hostTarget = new Button { Content = "Target" };
            var hostWindow = new Window { Width = 240, Height = 160, Content = hostTarget };
            hostWindow.Show();
            try
            {
                Assert.That(session.ShowOrActivate(), Is.True);
                session.PopupFreezeService.IsFrozen = true;
                session.ClockService.IsFrozen = true;
                session.ClockService.SetSpeedScale(0.25);
                session.PickerService.IsPicking = true;
                session.PickerService.SelectVisual(hostTarget);

                var devWindow = session.ActiveWindow;
                Assert.That(devWindow, Is.Not.Null);
                if (devWindow is null)
                {
                    return;
                }

                devWindow.Close();
                Dispatcher.UIThread.RunJobs();

                Assert.Multiple(() =>
                {
                    Assert.That(session.PopupFreezeService.IsFrozen, Is.False);
                    Assert.That(session.ClockService.IsFrozen, Is.False);
                    Assert.That(session.ClockService.IsModified, Is.False);
                    Assert.That(session.PickerService.IsPicking, Is.False);
                    Assert.That(session.PickerService.IsHotKeysActive, Is.False);
                    Assert.That(session.PickerService.SelectedVisual, Is.Null);
                    Assert.That(session.PickerService.FocusedElement, Is.Null);
                });
            }
            finally
            {
                hostWindow.Close();
            }
        });
    }

    [Test]
    public void SamePriorityStyles_LastDeclaredStyleWinsInStylesViewAndChangeProvenance()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var target = new Border();
            target.Classes.Add("first-rule");
            target.Classes.Add("second-rule");

            var firstStyle = new Style(x => x.OfType<Border>().Class("first-rule"))
            {
                Setters = { new Setter(Control.TagProperty, "FIRST") },
            };
            var secondStyle = new Style(x => x.OfType<Border>().Class("second-rule"))
            {
                Setters = { new Setter(Control.TagProperty, "SECOND") },
            };

            var host = new Window
            {
                Width = 200,
                Height = 120,
                Styles = { firstStyle, secondStyle },
                Content = target,
            };
            host.Show();
            try
            {
                host.UpdateLayout();
                Assert.That(target.Tag, Is.EqualTo("SECOND"));

                var locator = new XamlSourceInfoLocator();
                using var stylesVm = new ElementStylesViewModel(target, locator, clipboardProvider: null, _ => { });
                var matchingFrames = stylesVm.AppliedFrames
                    .Where(f => f.Setters.Any(s => s.Property == Control.TagProperty))
                    .ToList();
                Assert.That(matchingFrames, Has.Count.GreaterThanOrEqualTo(2));

                var firstSetter = matchingFrames
                    .SelectMany(f => f.Setters)
                    .First(s => s.Property == Control.TagProperty && s.ValueText.Contains("FIRST", StringComparison.Ordinal));
                var secondSetter = matchingFrames
                    .SelectMany(f => f.Setters)
                    .First(s => s.Property == Control.TagProperty && s.ValueText.Contains("SECOND", StringComparison.Ordinal));

                Assert.Multiple(() =>
                {
                    Assert.That(secondSetter.IsActive, Is.True);
                    Assert.That(firstSetter.IsActive, Is.False);
                });

                var record = new PropertyMutationRecord(
                    Target: target,
                    PropertyPath: "Tag",
                    PropertyName: "Tag",
                    AvaloniaProperty: Control.TagProperty,
                    OldValue: "SECOND",
                    NewValue: "LOCAL",
                    Timestamp: DateTimeOffset.UtcNow,
                    RootTarget: target,
                    EntryKind: PropertyEntryKind.Avalonia,
                    MutationKind: PropertyMutationKind.SetValue,
                    OldPriority: BindingPriority.Style,
                    HadLocalValue: false);
                var captured = ChangeContextCapture.Capture(record, target, locator);
                Assert.Multiple(() =>
                {
                    Assert.That(captured.StyleProvenance?.SelectorDescription, Does.Contain("second-rule"));
                    Assert.That(captured.StyleProvenance?.SelectorDescription, Does.Not.Contain("first-rule"));
                });
            }
            finally
            {
                host.Close();
            }
        });
    }

    [Test]
    public void LayoutEdit_OnDynamicResource_RevertsExpressionCleanly()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var border = new Border();
            border.Resources["CardMargin"] = new Thickness(6);
            border.Bind(Layoutable.MarginProperty, new DynamicResourceExtension("CardMargin"));

            var window = new Window { Width = 200, Height = 120, Content = border };
            window.Show();
            try
            {
                window.UpdateLayout();
                Assert.That(border.Margin, Is.EqualTo(new Thickness(6)));

                var ledger = new DevToolsChangeLedger(new XamlSourceInfoLocator());
                using var layoutVm = new ElementLayoutViewModel(border, ledger);
                layoutVm.MarginThickness = new Thickness(18);
                Assert.That(border.Margin, Is.EqualTo(new Thickness(18)));
                Assert.That(ledger.PendingCount, Is.EqualTo(1));

                var entry = ledger.Entries[0];
                Assert.That(ledger.Revert(entry), Is.True);
                window.UpdateLayout();
                Assert.That(border.Margin, Is.EqualTo(new Thickness(6)));

                // Changing the DynamicResource value proves the live expression survived revert.
                border.Resources["CardMargin"] = new Thickness(12);
                window.UpdateLayout();
                Assert.That(border.Margin, Is.EqualTo(new Thickness(12)));
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void PropertyPaneViewModel_BackgroundPropertyChanged_MarshalsSafelyToUIThread()
    {
        var model = new BackgroundNotifier { Title = "Initial" };
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var registry = DefaultPropertyEditorRegistry.Create();
            using var explorer = new PropertiesExplorerViewModel(
                model,
                "BackgroundNotifier",
                registry,
                NullPropertyMutationRecorder.Instance,
                [],
                () => false);
            var pane = explorer.NavigationFrames[0];

            Task.Run(() =>
            {
                for (var i = 0; i < 20; i++)
                {
                    model.Title = $"Update {i}";
                }
            }).GetAwaiter().GetResult();

            Dispatcher.UIThread.RunJobs();
            Assert.That(pane.Target, Is.SameAs(model));
        });
    }

    private sealed class BackgroundNotifier : INotifyPropertyChanged
    {
        private string _title = string.Empty;

        public string Title
        {
            get => _title;
            set
            {
                _title = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Title)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }
}
