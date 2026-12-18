using ClassicDiagnostics.Avalonia.Controls;

namespace ClassicDiagnostics.Avalonia.Tests.Controls;

[TestFixture]
public class DevIconTests
{
    [Test]
    public void AllDevIconKinds_ResolveValidGeometry()
    {
        foreach (var kind in Enum.GetValues<DevIconKind>())
        {
            var geometry = DevIcon.GetGeometry(kind);
            Assert.That(geometry, Is.Not.Null, $"Expected non-null geometry for {kind}");
        }
    }
}