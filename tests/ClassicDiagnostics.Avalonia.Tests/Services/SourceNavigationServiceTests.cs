using ClassicDiagnostics.Avalonia.Services;
using ClassicDiagnostics.Avalonia.Services.SourceMapping;

namespace ClassicDiagnostics.Avalonia.Tests.Services;

[TestFixture]
public class SourceNavigationServiceTests
{
    private string _tempDir = string.Empty;
    private string _tempAxamlFile = string.Empty;

    [SetUp]
    public void SetUp()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"cd-nav-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _tempAxamlFile = Path.Combine(_tempDir, "MainView.axaml");
        File.WriteAllText(_tempAxamlFile, "<UserControl />");
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Test]
    public void DetectEditorFromEnvironment_DetectsSupportedIdesAndFallsBack()
    {
        Assert.That(
            SourceNavigationService.DetectEditorFromEnvironment(
                key => key == "JETBRAINS_IDE" ? "Rider" : null,
                []),
            Is.EqualTo(ExternalEditorKind.Rider));

        Assert.That(
            SourceNavigationService.DetectEditorFromEnvironment(
                key => key == "CURSOR_TRACE_ID" ? "abc" : null,
                []),
            Is.EqualTo(ExternalEditorKind.Cursor));

        Assert.That(
            SourceNavigationService.DetectEditorFromEnvironment(
                key => key == "VSCODE_PID" ? "1234" : null,
                []),
            Is.EqualTo(ExternalEditorKind.VisualStudioCode));

        Assert.That(
            SourceNavigationService.DetectEditorFromEnvironment(
                key => key == "VisualStudioVersion" ? "17.0" : null,
                []),
            Is.EqualTo(ExternalEditorKind.VisualStudio));

        Assert.That(
            SourceNavigationService.DetectEditorFromEnvironment(
                _ => null,
                ["JetBrains.Debugger.Worker.exe", "rider64.exe"]),
            Is.EqualTo(ExternalEditorKind.Rider));

        Assert.That(
            SourceNavigationService.DetectEditorFromEnvironment(
                _ => null,
                ["Code.exe"]),
            Is.EqualTo(ExternalEditorKind.VisualStudioCode));

        Assert.That(
            SourceNavigationService.DetectEditorFromEnvironment(
                _ => null,
                ["Cursor.exe"]),
            Is.EqualTo(ExternalEditorKind.Cursor));

        Assert.That(
            SourceNavigationService.DetectEditorFromEnvironment(
                _ => null,
                ["VsDebugConsole.exe", "devenv.exe"]),
            Is.EqualTo(ExternalEditorKind.VisualStudio));

        Assert.That(
            SourceNavigationService.DetectEditorFromEnvironment(
                _ => null,
                ["explorer.exe"]),
            Is.EqualTo(ExternalEditorKind.SystemDefault));
    }

    [Test]
    public void ResolveLaunchSpec_GeneratesExpectedCommandsAndUriFallbacks()
    {
        var location = new SourceLocation(_tempAxamlFile, new Uri(_tempAxamlFile), 42, 7, SourceOriginKind.Xaml);

        var riderSpec = SourceNavigationService.ResolveLaunchSpec(
            ExternalEditorKind.AutoDetect,
            ExternalEditorKind.Rider,
            null,
            null,
            location,
            name => name == "rider64.exe" ? @"C:\Tools\rider64.exe" : null);
        Assert.That(riderSpec.FileName, Is.EqualTo(@"C:\Tools\rider64.exe"));
        Assert.That(riderSpec.Arguments, Is.EqualTo($"--line 42 --column 7 \"{_tempAxamlFile}\""));
        Assert.That(riderSpec.UseShellExecute, Is.False);

        var vscodeCliSpec = SourceNavigationService.ResolveLaunchSpec(
            ExternalEditorKind.VisualStudioCode,
            ExternalEditorKind.SystemDefault,
            null,
            null,
            location,
            name => name == "code.cmd" ? @"C:\Tools\code.cmd" : null);
        Assert.That(vscodeCliSpec.Arguments, Is.EqualTo($"-g \"{_tempAxamlFile}:42:7\""));

        var vscodeUriSpec = SourceNavigationService.ResolveLaunchSpec(
            ExternalEditorKind.VisualStudioCode,
            ExternalEditorKind.SystemDefault,
            null,
            null,
            location,
            _ => null);
        Assert.That(vscodeUriSpec.UseShellExecute, Is.True);
        Assert.That(vscodeUriSpec.FileName, Does.StartWith("vscode://file/"));
        Assert.That(vscodeUriSpec.FileName, Does.EndWith(":42:7"));

        var cursorUriSpec = SourceNavigationService.ResolveLaunchSpec(
            ExternalEditorKind.Cursor,
            ExternalEditorKind.SystemDefault,
            null,
            null,
            location,
            _ => null);
        Assert.That(cursorUriSpec.UseShellExecute, Is.True);
        Assert.That(cursorUriSpec.FileName, Does.StartWith("cursor://file/"));
        Assert.That(cursorUriSpec.FileName, Does.EndWith(":42:7"));

        var vsSpec = SourceNavigationService.ResolveLaunchSpec(
            ExternalEditorKind.VisualStudio,
            ExternalEditorKind.SystemDefault,
            null,
            null,
            location,
            name => name == "devenv.exe" ? @"C:\VS\devenv.exe" : null);
        Assert.That(vsSpec.Arguments, Is.EqualTo($"/Edit \"{_tempAxamlFile}\" /Command \"Edit.GoTo 42\""));

        var customSpec = SourceNavigationService.ResolveLaunchSpec(
            ExternalEditorKind.Custom,
            ExternalEditorKind.SystemDefault,
            "my-editor",
            "\"{file}\" +{line}:{column}",
            location,
            _ => null);
        Assert.That(customSpec.FileName, Is.EqualTo("my-editor"));
        Assert.That(customSpec.Arguments, Is.EqualTo($"\"{_tempAxamlFile}\" +42:7"));

        var defaultSpec = SourceNavigationService.ResolveLaunchSpec(
            ExternalEditorKind.SystemDefault,
            ExternalEditorKind.Rider,
            null,
            null,
            location,
            _ => null);
        Assert.That(defaultSpec.UseShellExecute, Is.True);
        Assert.That(defaultSpec.FileName, Is.EqualTo(_tempAxamlFile));
    }

    [Test]
    public void Open_InvokesCustomHandlerFirstAndFallsBackWhenUnhandled()
    {
        var handled = new[] { true };
        var handlerCalls = 0;
        var launched = new List<ExternalEditorLaunchSpec>();
        var options = new DevToolsOptions
        {
            PersistSettings = false,
            OpenSourceHandler = (file, line, col) =>
            {
                handlerCalls++;
                Assert.That(file, Is.EqualTo(_tempAxamlFile));
                Assert.That(line, Is.EqualTo(15));
                Assert.That(col, Is.EqualTo(3));
                return handled[0];
            },
        };
        using var settings = new DevToolsSettingsService(options);
        settings.ExternalEditor = ExternalEditorKind.VisualStudioCode;

        var nav = new SourceNavigationService(
            options,
            settings,
            processStarter: spec =>
            {
                launched.Add(spec);
                return true;
            },
            executableResolver: _ => null,
            detectedEditorOverride: ExternalEditorKind.SystemDefault);

        var location = new SourceLocation(_tempAxamlFile, new Uri(_tempAxamlFile), 15, 3, SourceOriginKind.Xaml);
        var firstResult = nav.Open(location);
        Assert.That(firstResult.Success, Is.True);
        Assert.That(handlerCalls, Is.EqualTo(1));
        Assert.That(launched, Is.Empty);

        handled[0] = false;
        var secondResult = nav.Open(location);
        Assert.That(secondResult.Success, Is.True);
        Assert.That(handlerCalls, Is.EqualTo(2));
        Assert.That(launched, Has.Count.EqualTo(1));
        Assert.That(launched[0].FileName, Does.StartWith("vscode://file/"));
    }

    [Test]
    public void DevToolsSettingsService_PersistsExternalEditorPreferences()
    {
        using (var first = new DevToolsSettingsService(new DevToolsOptions
               {
                   SettingsDirectory = _tempDir,
                   SettingsProfile = "EditorTest",
               }))
        {
            first.ExternalEditor = ExternalEditorKind.Custom;
            first.CustomEditorCommand = "notepad++.exe";
            first.CustomEditorArguments = "-n{line} -c{column} \"{file}\"";
            first.SaveNow();
        }

        using var second = new DevToolsSettingsService(new DevToolsOptions
        {
            SettingsDirectory = _tempDir,
            SettingsProfile = "EditorTest",
        });
        Assert.That(second.ExternalEditor, Is.EqualTo(ExternalEditorKind.Custom));
        Assert.That(second.CustomEditorCommand, Is.EqualTo("notepad++.exe"));
        Assert.That(second.CustomEditorArguments, Is.EqualTo("-n{line} -c{column} \"{file}\""));
    }

    [Test]
    public void CustomUrl_ValidatesFormatsEncodesAndPersists()
    {
        Assert.That(SourceNavigationService.IsValidUrlTemplate("vscode://file/{file}:{line}:{column}"), Is.True);
        Assert.That(SourceNavigationService.IsValidUrlTemplate("jetbrains+rd://open?file={file}"), Is.True);
        Assert.That(SourceNavigationService.IsValidUrlTemplate(string.Empty), Is.False);
        Assert.That(SourceNavigationService.IsValidUrlTemplate(@"C:\Tools\editor.exe"), Is.False);
        Assert.That(SourceNavigationService.IsValidUrlTemplate("://missing-scheme"), Is.False);

        var winLocation = new SourceLocation(
            @"E:\My Projects\App\Main View.axaml",
            new Uri("file:///E:/My%20Projects/App/Main%20View.axaml"),
            24,
            9,
            SourceOriginKind.Xaml);
        var winSpec = SourceNavigationService.ResolveLaunchSpec(
            ExternalEditorKind.CustomUrl,
            ExternalEditorKind.SystemDefault,
            null,
            null,
            winLocation,
            _ => null,
            "zed://file/{file}:{line}:{column}");
        Assert.That(winSpec.UseShellExecute, Is.True);
        Assert.That(winSpec.FileName, Is.EqualTo("zed://file/E:/My%20Projects/App/Main%20View.axaml:24:9"));

        var posixLocation = new SourceLocation(
            "/Users/me/My App/Main.axaml",
            new Uri("file:///Users/me/My%20App/Main.axaml"),
            10,
            2,
            SourceOriginKind.Xaml);
        var posixUrl = SourceNavigationService.FormatCustomUrl("vscode://file/{file}:{line}:{column}", posixLocation);
        Assert.That(posixUrl, Is.EqualTo("vscode://file/Users/me/My%20App/Main.axaml:10:2"));

        var rawUrl = SourceNavigationService.FormatCustomUrl("custom://open?path={fileRaw}&line={line}", winLocation);
        Assert.That(rawUrl, Is.EqualTo(@"custom://open?path=E:\My Projects\App\Main View.axaml&line=24"));

        var fallbackSpec = SourceNavigationService.ResolveLaunchSpec(
            ExternalEditorKind.CustomUrl,
            ExternalEditorKind.SystemDefault,
            null,
            null,
            winLocation,
            _ => null,
            "not-a-url");
        Assert.That(fallbackSpec.DisplayName, Is.EqualTo("System Default"));
        Assert.That(fallbackSpec.FileName, Is.EqualTo(winLocation.FilePath));

        using (var first = new DevToolsSettingsService(new DevToolsOptions
               {
                   SettingsDirectory = _tempDir,
                   SettingsProfile = "UrlEditorTest",
               }))
        {
            first.ExternalEditor = ExternalEditorKind.CustomUrl;
            first.CustomEditorUrlTemplate = "windsurf://file/{file}:{line}:{column}";
            first.SaveNow();
        }

        using var second = new DevToolsSettingsService(new DevToolsOptions
        {
            SettingsDirectory = _tempDir,
            SettingsProfile = "UrlEditorTest",
        });
        Assert.That(second.ExternalEditor, Is.EqualTo(ExternalEditorKind.CustomUrl));
        Assert.That(second.CustomEditorUrlTemplate, Is.EqualTo("windsurf://file/{file}:{line}:{column}"));
    }
}
