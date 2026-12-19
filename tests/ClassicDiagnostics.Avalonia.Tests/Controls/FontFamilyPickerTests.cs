using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using ClassicDiagnostics.Avalonia.Controls;
using ClassicDiagnostics.Avalonia.Inspection.Properties;
using ClassicDiagnostics.Avalonia.Services;
using ClassicDiagnostics.Avalonia.Views;
using ClassicDiagnostics.Avalonia.Views.Elements.Properties.Editors;

namespace ClassicDiagnostics.Avalonia.Tests.Controls;

[TestFixture]
public class FontFamilyPickerTests
{
    [Test]
    public void NormalizeSearchText_StripsDiacriticsWhitespaceAndCase()
    {
        Assert.That(
            FontFamilyCatalog.NormalizeSearchText("  Café   Déjà  vu  "),
            Is.EqualTo("CAFE DEJA VU"));
        Assert.That(FontFamilyCatalog.NormalizeSearchText("   "), Is.EqualTo(string.Empty));
        Assert.That(FontFamilyCatalog.NormalizeSearchText(null), Is.EqualTo(string.Empty));
    }

    [Test]
    public void CustomAndMissingItems_DistinguishEmbeddedFontsFromUninstalled()
    {
        var fallbackStack = FontFamily.Parse("Segoe UI, Arial");
        var customItem = FontFamilyCatalog.CreateCustomItem(fallbackStack);
        Assert.That(customItem.IsCustom, Is.True);
        Assert.That(customItem.IsMissing, Is.False);
        Assert.That(customItem.DisplayName, Is.EqualTo(fallbackStack.Name));

        var missingItem = FontFamilyCatalog.CreateMissingItem("DefinitelyNotInstalledFontXYZ");
        Assert.That(missingItem.IsMissing, Is.True);
        Assert.That(missingItem.HasWarning, Is.True);
        Assert.That(missingItem.PreviewFontFamily, Is.EqualTo(FontFamily.Default));
        Assert.That(missingItem.DisplayName, Does.Contain("(Not Installed)"));

        // Unresolvable embedded URI font must not throw during preview — falls back safely to FontFamily.Default.
        var badEmbedded = FontFamily.Parse("avares://ClassicDiagnostics.Avalonia/Assets/Fonts#NonExistentFont");
        var badEmbeddedItem = FontFamilyCatalog.CreateCustomItem(badEmbedded);
        Assert.That(badEmbeddedItem.IsCustom, Is.True);
        Assert.That(badEmbeddedItem.HasWarning, Is.True);
        Assert.That(badEmbeddedItem.PreviewFontFamily, Is.EqualTo(FontFamily.Default));
        Assert.That(badEmbeddedItem.DisplayName, Does.Contain("(Embedded)"));
    }

    [Test]
    public void FontFamilyPicker_KeepsSearchIsolated_AndSupportsResetAndUnsetSafety()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var app = Application.Current;
            Assert.That(app, Is.Not.Null);
            if (app is null)
            {
                return;
            }

            var textBlock = new TextBlock();
            using var explorer = new PropertiesExplorerViewModel(
                textBlock,
                "TextBlock",
                PropertyEditorRegistry.CreateDefault(),
                NullPropertyMutationRecorder.Instance,
                [],
                () => false);
            var fontEntry = explorer.NavigationFrames[0].VisibleEntries.First(e => e.Name == nameof(TextBlock.FontFamily));
            Assert.That(fontEntry.Priority, Is.EqualTo(BindingPriority.Unset));

            var context = new PropertyEditorContext(
                fontEntry,
                explorer,
                () => { },
                v => (fontEntry.TrySetValue(v, out var err), err));
            var picker = (FontFamilyPicker)new FontFamilyPropertyEditorProvider().CreateInlineEditor(context).ValueControl;

            using var session = new DevToolsSession(app, new DevToolsOptions());
            var window = new DevToolsWindow(session)
            {
                Width = 360,
                Height = 160,
                Content = picker,
            };
            window.Show();
            try
            {
                window.UpdateLayout();
                var acb = picker.GetVisualDescendants().OfType<AutoCompleteBox>().Single();
                var originalFont = picker.SelectedFontFamily;

                // Typing unmatched search text and pressing Escape restores committed selection without promoting Unset.
                acb.SetCurrentValue(AutoCompleteBox.TextProperty, "zz_unmatched_query");
                acb.RaiseEvent(new KeyEventArgs
                {
                    RoutedEvent = InputElement.KeyDownEvent,
                    Key = Key.Escape,
                });
                Assert.That(picker.SelectedFontFamily, Is.EqualTo(originalFont));
                Assert.That(fontEntry.Priority, Is.EqualTo(BindingPriority.Unset));

                // Explicit Reset clears to FontFamily.Default (or null when AllowNull is true).
                var embedded = FontFamily.Parse("avares://ClassicDiagnostics.Avalonia/Assets/Fonts#Source Sans Pro");
                Assert.That(fontEntry.TrySetValue(embedded, out _), Is.True);
                Assert.That(picker.HasExplicitFontFamily, Is.True);

                picker.ResetCommand.Execute(null);
                Assert.That(picker.SelectedFontFamily, Is.EqualTo(FontFamily.Default));

                picker.AllowNull = true;
                picker.ResetCommand.Execute(null);
                Assert.That(picker.SelectedFontFamily, Is.Null);
                Assert.That(picker.HasExplicitFontFamily, Is.False);
            }
            finally
            {
                window.Close();
            }
        });
    }
}
