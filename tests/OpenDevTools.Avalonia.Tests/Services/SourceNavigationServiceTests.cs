using OpenDevTools.Avalonia.Services;
using OpenDevTools.Avalonia.Services.SourceMapping;

namespace OpenDevTools.Avalonia.Tests.Services;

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

        var vscodeNativeName = OperatingSystem.IsWindows() ? "Code.exe" : "code";
        var vscodeNativePath = OperatingSystem.IsWindows() ? @"C:\Tools\Code.exe" : "/usr/bin/code";
        var vscodeCliSpec = SourceNavigationService.ResolveLaunchSpec(
            ExternalEditorKind.VisualStudioCode,
            ExternalEditorKind.SystemDefault,
            null,
            null,
            location,
            name => name == vscodeNativeName ? vscodeNativePath : null);
        Assert.That(vscodeCliSpec.FileName, Is.EqualTo(vscodeNativePath));
        Assert.That(vscodeCliSpec.Arguments, Is.EqualTo($"-g \"{_tempAxamlFile}:42:7\""));
        Assert.That(vscodeCliSpec.ArgumentList, Is.EqualTo(new[] { "-g", $"{_tempAxamlFile}:42:7" }));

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

    [Test]
    public void SecurityHardening_BlocksBatchInjectionDangerousSchemesAndExecutables()
    {
        var unsafePath = Path.Combine(_tempDir, "a&calc.axaml");
        File.WriteAllText(unsafePath, "<UserControl />");
        var unsafeLocation = new SourceLocation(unsafePath, new Uri(unsafePath), 12, 4, SourceOriginKind.Xaml);
        var pipeLocation = new SourceLocation(Path.Combine(_tempDir, "a|whoami.axaml"), null, 12, 4, SourceOriginKind.Xaml);

        // Windows VS Code / Cursor must prefer URI over .cmd wrapper when native .exe is absent.
        if (OperatingSystem.IsWindows())
        {
            var codeCmdOnly = SourceNavigationService.ResolveLaunchSpec(
                ExternalEditorKind.VisualStudioCode,
                ExternalEditorKind.SystemDefault,
                null,
                null,
                unsafeLocation,
                name => name == "code.cmd" ? @"C:\Missing\code.cmd" : null);
            Assert.That(codeCmdOnly.UseShellExecute, Is.True);
            Assert.That(codeCmdOnly.FileName, Does.StartWith("vscode://file/"));
            Assert.That(codeCmdOnly.ValidationError, Is.Null);
        }

        // Batch launchers (e.g., rider.cmd or custom .bat) must reject shell metacharacters (& and |).
        var riderCmdSpec = SourceNavigationService.ResolveLaunchSpec(
            ExternalEditorKind.Rider,
            ExternalEditorKind.SystemDefault,
            null,
            null,
            unsafeLocation,
            name => name == "rider.cmd" ? @"C:\Tools\rider.cmd" : null);
        Assert.That(riderCmdSpec.ValidationError, Is.Not.Null.And.Not.Empty);

        var riderPipeSpec = SourceNavigationService.ResolveLaunchSpec(
            ExternalEditorKind.Rider,
            ExternalEditorKind.SystemDefault,
            null,
            null,
            pipeLocation,
            name => name == "rider.cmd" ? @"C:\Tools\rider.cmd" : null);
        Assert.That(riderPipeSpec.ValidationError, Is.Not.Null.And.Not.Empty);

        var customBatSpec = SourceNavigationService.ResolveLaunchSpec(
            ExternalEditorKind.Custom,
            ExternalEditorKind.SystemDefault,
            @"C:\Tools\launch.bat",
            "\"{file}\" --line={line}",
            unsafeLocation,
            _ => null);
        Assert.That(customBatSpec.ValidationError, Is.Not.Null.And.Not.Empty);

        // Custom native command must tokenize into ArgumentList so spaces/quotes cannot inject flags.
        var customNativeSpec = SourceNavigationService.ResolveLaunchSpec(
            ExternalEditorKind.Custom,
            ExternalEditorKind.SystemDefault,
            @"C:\Tools\editor.exe",
            "--goto \"{file}:{line}:{column}\" --reuse-window",
            unsafeLocation,
            _ => null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(customNativeSpec.ValidationError, Is.Null);
            Assert.That(customNativeSpec.ArgumentList, Is.EqualTo(new[] { "--goto", $"{unsafePath}:12:4", "--reuse-window" }));
        }

        // CustomUrl must reject dangerous URI schemes and unsafe {fileRaw} characters.
        using (Assert.EnterMultipleScope())
        {
            Assert.That(SourceNavigationService.IsValidUrlTemplate("file://{file}"), Is.False);
            Assert.That(SourceNavigationService.IsValidUrlTemplate("javascript://open?{file}"), Is.False);
            Assert.That(SourceNavigationService.IsValidUrlTemplate("ms-msdt://id?file={file}"), Is.False);
            Assert.That(SourceNavigationService.IsValidUrlTemplate("search-ms://query={file}"), Is.False);
            Assert.That(SourceNavigationService.IsValidUrlTemplate("cmd://open/{file}"), Is.False);
            Assert.That(SourceNavigationService.IsValidUrlTemplate("data://text/plain,{file}"), Is.False);
            Assert.That(SourceNavigationService.FormatCustomUrl("custom://open?path={fileRaw}", unsafeLocation), Is.Null);
        }

        var blockedSchemeSpec = SourceNavigationService.ResolveLaunchSpec(
            ExternalEditorKind.CustomUrl,
            ExternalEditorKind.SystemDefault,
            null,
            null,
            unsafeLocation,
            _ => null,
            "ms-msdt://id/{file}");
        Assert.That(blockedSchemeSpec.ValidationError, Is.Not.Null.And.Not.Empty);

        // SystemDefault must refuse launching executable/script extensions via UseShellExecute.
        var exeFile = Path.Combine(_tempDir, "payload.exe");
        File.WriteAllText(exeFile, "stub");
        var exeLocation = new SourceLocation(exeFile, new Uri(exeFile), 1, 1, SourceOriginKind.External);
        var defaultExeSpec = SourceNavigationService.ResolveLaunchSpec(
            ExternalEditorKind.SystemDefault,
            ExternalEditorKind.SystemDefault,
            null,
            null,
            exeLocation,
            _ => null);
        Assert.That(defaultExeSpec.ValidationError, Is.Not.Null.And.Not.Empty);

        // Open() must surface ValidationError without invoking processStarter.
        var starterCalled = false;
        var options = new DevToolsOptions { PersistSettings = false };
        using var settings = new DevToolsSettingsService(options);
        settings.ExternalEditor = ExternalEditorKind.SystemDefault;
        var nav = new SourceNavigationService(
            options,
            settings,
            processStarter: _ =>
            {
                starterCalled = true;
                return true;
            },
            executableResolver: _ => null,
            detectedEditorOverride: ExternalEditorKind.SystemDefault);
        var openResult = nav.Open(exeLocation);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(openResult.Success, Is.False);
            Assert.That(openResult.ErrorMessage, Is.Not.Null.And.Not.Empty);
            Assert.That(starterCalled, Is.False);
        }
    }
}
