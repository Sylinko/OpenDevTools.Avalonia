using Avalonia.Media;
using OpenDevTools.Avalonia.Controls;

namespace OpenDevTools.Avalonia.Tests.Controls;

[TestFixture]
public class DevColorPickerViewModelTests
{
    [Test]
    public void HsvAndHslConversions_RoundTripAccurately()
    {
        var samples = new[]
        {
            Color.FromArgb(255, 59, 130, 246),
            Color.FromArgb(255, 239, 68, 68),
            Color.FromArgb(255, 34, 197, 94),
            Color.FromArgb(255, 234, 179, 8),
            Color.FromArgb(255, 168, 85, 247),
            Color.FromArgb(255, 255, 255, 255),
            Color.FromArgb(255, 0, 0, 0),
        };

        foreach (var sample in samples)
        {
            DevColorPickerViewModel.RgbToHsv(sample, out var h, out var s, out var v);
            var hsvBack = DevColorPickerViewModel.HsvToRgb(h, s, v, sample.A);
            Assert.That(hsvBack.R, Is.EqualTo(sample.R).Within(1));
            Assert.That(hsvBack.G, Is.EqualTo(sample.G).Within(1));
            Assert.That(hsvBack.B, Is.EqualTo(sample.B).Within(1));

            DevColorPickerViewModel.RgbToHsl(sample, out var hh, out var hs, out var hl);
            var hslBack = DevColorPickerViewModel.HslToRgb(hh, hs, hl, sample.A);
            Assert.That(hslBack.R, Is.EqualTo(sample.R).Within(1));
            Assert.That(hslBack.G, Is.EqualTo(sample.G).Within(1));
            Assert.That(hslBack.B, Is.EqualTo(sample.B).Within(1));
        }
    }

    [Test]
    public void SelectingBlackOrWhite_PreservesExistingHue()
    {
        var vm = new DevColorPickerViewModel(Color.FromRgb(59, 130, 246));
        var initialHue = vm.Hue;
        Assert.That(initialHue, Is.GreaterThan(200));

        vm.Value = 0.0;
        Assert.That(vm.Color, Is.EqualTo(Colors.Black));
        Assert.That(vm.Hue, Is.EqualTo(initialHue).Within(0.1));

        vm.SetColorFromExternal(Colors.White);
        Assert.That(vm.Hue, Is.EqualTo(initialHue).Within(0.1));
    }

    [Test]
    public void HexRgbHslEdits_RevertAndNullWorkProperly()
    {
        var original = Color.FromArgb(255, 0x3B, 0x82, 0xF6);
        var vm = new DevColorPickerViewModel(original, canSetNull: true);
        Color? lastEmitted = null;
        var nullRequested = false;
        vm.UserColorChanged += c => lastEmitted = c;
        vm.NullRequested += (_, _) => nullRequested = true;

        Assert.That(vm.HasChanged, Is.False);
        Assert.That(vm.RevertCommand.CanExecute(null), Is.False);

        Assert.That(vm.ApplyHexText("EF4444"), Is.True);
        Assert.That(vm.Color, Is.EqualTo(Color.FromRgb(0xEF, 0x44, 0x44)));
        Assert.That(lastEmitted, Is.EqualTo(vm.Color));
        Assert.That(vm.HasChanged, Is.True);

        Assert.That(vm.ApplyHexText("not-a-color"), Is.False);
        Assert.That(vm.Color, Is.EqualTo(Color.FromRgb(0xEF, 0x44, 0x44)));

        vm.InputFormat = ColorInputFormat.Rgb;
        Assert.That(vm.ApplyChannelText(0, "10"), Is.True);
        Assert.That(vm.Color.R, Is.EqualTo(10));

        vm.InputFormat = ColorInputFormat.Hsl;
        Assert.That(vm.ApplyChannelText(0, "120"), Is.True);
        Assert.That(vm.Hue, Is.EqualTo(120).Within(0.5));

        vm.RevertCommand.Execute(null);
        Assert.That(vm.Color, Is.EqualTo(original));
        Assert.That(vm.HasChanged, Is.False);

        vm.SetNullCommand.Execute(null);
        Assert.That(nullRequested, Is.True);
    }

    [Test]
    public void RevertWithSubscriber_DoesNotEmitUserColorChanged_AndHslSaturationPreservesHueOnAchromatic()
    {
        var original = Color.FromRgb(0x3B, 0x82, 0xF6);
        var vm = new DevColorPickerViewModel(original);
        var userColorChangedCount = 0;
        var revertRequestedCount = 0;
        vm.UserColorChanged += _ => userColorChangedCount++;
        vm.RevertRequested += (_, _) => revertRequestedCount++;

        Assert.That(vm.ApplyHexText("EF4444"), Is.True);
        Assert.That(userColorChangedCount, Is.EqualTo(1));

        vm.Revert();
        Assert.Multiple(() =>
        {
            Assert.That(revertRequestedCount, Is.EqualTo(1));
            Assert.That(userColorChangedCount, Is.EqualTo(1));
        });

        var achromatic = new DevColorPickerViewModel(Colors.White);
        achromatic.SetColorFromExternal(Color.FromRgb(59, 130, 246));
        var blueHue = achromatic.Hue;
        achromatic.SetColorFromExternal(Colors.White);
        Assert.That(achromatic.Hue, Is.EqualTo(blueHue).Within(0.1));

        achromatic.InputFormat = ColorInputFormat.Hsl;
        Assert.That(achromatic.ApplyChannelText(1, "50"), Is.True);
        Assert.That(achromatic.Hue, Is.EqualTo(blueHue).Within(0.1));
    }
}
