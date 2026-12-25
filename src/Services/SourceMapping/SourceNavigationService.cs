using System.Diagnostics;
using System.Runtime.InteropServices;

namespace OpenDevTools.Avalonia.Services.SourceMapping;

internal sealed class SourceNavigationService : ISourceNavigationService
{
    private const uint Th32CsSnapProcess = 0x00000002;
    private const int MaxAncestorDepth = 6;
    private static readonly IntPtr InvalidHandleValue = new(-1);

    private readonly DevToolsOptions _options;
    private readonly DevToolsSettingsService _settings;
    private readonly Func<ExternalEditorLaunchSpec, bool> _processStarter;
    private readonly Func<string, string?> _executableResolver;
    private readonly Action<string>? _onOpenFailed;
    private readonly Lazy<ExternalEditorKind> _detectedEditor;

    public SourceNavigationService(
        DevToolsOptions options,
        DevToolsSettingsService settings,
        Func<ExternalEditorLaunchSpec, bool>? processStarter = null,
        Func<string, string?>? executableResolver = null,
        ExternalEditorKind? detectedEditorOverride = null,
        Action<string>? onOpenFailed = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _processStarter = processStarter ?? StartProcess;
        _executableResolver = executableResolver ?? ResolveExecutable;
        _onOpenFailed = onOpenFailed;
        _detectedEditor = detectedEditorOverride is { } overrideKind
            ? new Lazy<ExternalEditorKind>(overrideKind)
            : new Lazy<ExternalEditorKind>(
                static () => DetectEditorFromEnvironment(Environment.GetEnvironmentVariable, GetAncestorProcessNames()),
                LazyThreadSafetyMode.ExecutionAndPublication);
    }

    public ExternalEditorKind DetectedEditor => _detectedEditor.Value;

    public string DetectedEditorDisplayName => GetEditorDisplayName(DetectedEditor);

    public bool CanOpen(SourceLocation? location)
    {
        return location is { IsLocalFile: true };
    }

    public string GetOpenActionLabel(SourceLocation location)
    {
        var effectiveKind = _settings.ExternalEditor == ExternalEditorKind.AutoDetect
            ? DetectedEditor
            : _settings.ExternalEditor;
        return $"Open {location.DisplayText} in {GetEditorDisplayName(effectiveKind)}";
    }

    public SourceNavigationResult Open(SourceLocation location)
    {
        var result = OpenCore(location);
        if (!result.Success)
        {
            _onOpenFailed?.Invoke(result.ErrorMessage ?? "Failed to open source location.");
        }

        return result;
    }

    private SourceNavigationResult OpenCore(SourceLocation location)
    {
        if (!location.IsLocalFile || location.FilePath is not { Length: > 0 } filePath)
        {
            return new SourceNavigationResult(false, "Source file is not available on disk.");
        }

        if (ContainsControlCharacters(filePath))
        {
            return new SourceNavigationResult(false, "Source file path contains invalid control characters.");
        }

        try
        {
            if (_options.OpenSourceHandler?.Invoke(filePath, location.LineNumber, location.LinePosition) is true)
            {
                return new SourceNavigationResult(true, LaunchedTarget: "Custom host handler");
            }
        }
        catch (Exception ex)
        {
            return new SourceNavigationResult(false, ex.Message);
        }

        var spec = ResolveLaunchSpec(
            _settings.ExternalEditor,
            DetectedEditor,
            _settings.CustomEditorCommand,
            _settings.CustomEditorArguments,
            location,
            _executableResolver,
            _settings.CustomEditorUrlTemplate);

        try
        {
            var started = _processStarter(spec);
            return started
                ? new SourceNavigationResult(true, LaunchedTarget: spec.DisplayName)
                : new SourceNavigationResult(false, $"Could not launch {spec.DisplayName}.");
        }
        catch (Exception ex)
        {
            return new SourceNavigationResult(false, ex.Message);
        }
    }

    internal static string GetEditorDisplayName(ExternalEditorKind kind) => kind switch
    {
        ExternalEditorKind.AutoDetect => "Auto-detect",
        ExternalEditorKind.Rider => "JetBrains Rider",
        ExternalEditorKind.VisualStudioCode => "VS Code",
        ExternalEditorKind.Cursor => "Cursor",
        ExternalEditorKind.VisualStudio => "Visual Studio",
        ExternalEditorKind.Custom => "Custom Command",
        ExternalEditorKind.CustomUrl => "Custom URL",
        _ => "System Default",
    };

    internal static ExternalEditorKind DetectEditorFromEnvironment(
        Func<string, string?> getEnv,
        IReadOnlyList<string> ancestorProcessNames)
    {
        // Environment hints are fast and reliable when launched from an IDE terminal or debug session.
        if (!string.IsNullOrEmpty(getEnv("JETBRAINS_IDE")) ||
            !string.IsNullOrEmpty(getEnv("RESHARPER_HOST_BIN")) ||
            ContainsIgnoreCase(getEnv("TERMINAL_EMULATOR"), "JetBrains"))
        {
            return ExternalEditorKind.Rider;
        }

        if (!string.IsNullOrEmpty(getEnv("CURSOR_TRACE_ID")) ||
            ContainsIgnoreCase(getEnv("TERM_PROGRAM"), "cursor") ||
            ContainsIgnoreCase(getEnv("VSCODE_GIT_ASKPASS_NODE"), "cursor"))
        {
            return ExternalEditorKind.Cursor;
        }

        if (!string.IsNullOrEmpty(getEnv("VSCODE_PID")) ||
            !string.IsNullOrEmpty(getEnv("VSCODE_IPC_HOOK_CLI")) ||
            string.Equals(getEnv("TERM_PROGRAM"), "vscode", StringComparison.OrdinalIgnoreCase))
        {
            return ExternalEditorKind.VisualStudioCode;
        }

        if (!string.IsNullOrEmpty(getEnv("VisualStudioVersion")) ||
            !string.IsNullOrEmpty(getEnv("VisualStudioDir")) ||
            !string.IsNullOrEmpty(getEnv("VSAPPIDDIR")))
        {
            return ExternalEditorKind.VisualStudio;
        }

        foreach (var rawName in ancestorProcessNames)
        {
            if (string.IsNullOrWhiteSpace(rawName))
            {
                continue;
            }

            if (ContainsIgnoreCase(rawName, "rider") || ContainsIgnoreCase(rawName, "jetbrains.debugger"))
            {
                return ExternalEditorKind.Rider;
            }

            if (ContainsIgnoreCase(rawName, "cursor"))
            {
                return ExternalEditorKind.Cursor;
            }

            if (string.Equals(rawName, "code", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(rawName, "code.exe", StringComparison.OrdinalIgnoreCase))
            {
                return ExternalEditorKind.VisualStudioCode;
            }

            if (ContainsIgnoreCase(rawName, "devenv") || ContainsIgnoreCase(rawName, "vsdebugconsole"))
            {
                return ExternalEditorKind.VisualStudio;
            }
        }

        return ExternalEditorKind.SystemDefault;
    }

    internal static bool IsValidUrlTemplate(string? template)
    {
        if (string.IsNullOrWhiteSpace(template))
        {
            return false;
        }

        var trimmed = template.Trim();
        var schemeEnd = trimmed.IndexOf("://", StringComparison.Ordinal);
        if (schemeEnd <= 0)
        {
            return false;
        }

        for (var i = 0; i < schemeEnd; i++)
        {
            var ch = trimmed[i];
            if (!char.IsAsciiLetterOrDigit(ch) && ch is not ('+' or '-' or '.'))
            {
                return false;
            }
        }

        return char.IsAsciiLetter(trimmed[0]);
    }

    internal static string? FormatCustomUrl(string? template, SourceLocation location)
    {
        if (!IsValidUrlTemplate(template) || location.FilePath is not { Length: > 0 } file)
        {
            return null;
        }

        var trimmed = template?.Trim() ?? string.Empty;
        var normalized = file.Replace('\\', '/');
        var encoded = Uri.EscapeDataString(normalized)
            .Replace("%2F", "/", StringComparison.OrdinalIgnoreCase)
            .Replace("%3A", ":", StringComparison.OrdinalIgnoreCase);

        var line = Math.Max(1, location.LineNumber).ToString(CultureInfo.InvariantCulture);
        var column = Math.Max(1, location.LinePosition).ToString(CultureInfo.InvariantCulture);

        var result = encoded.StartsWith('/')
            ? trimmed.Replace("/{file}", encoded, StringComparison.OrdinalIgnoreCase)
            : trimmed;

        var formatted = result
            .Replace("{file}", encoded, StringComparison.OrdinalIgnoreCase)
            .Replace("{fileRaw}", file, StringComparison.OrdinalIgnoreCase)
            .Replace("{line}", line, StringComparison.OrdinalIgnoreCase)
            .Replace("{column}", column, StringComparison.OrdinalIgnoreCase);

        return ContainsControlCharacters(formatted) ? null : formatted;
    }

    internal static ExternalEditorLaunchSpec ResolveLaunchSpec(
        ExternalEditorKind configuredKind,
        ExternalEditorKind detectedKind,
        string? customCommand,
        string? customArguments,
        SourceLocation location,
        Func<string, string?>? executableResolver = null,
        string? customUrlTemplate = null)
    {
        var effectiveKind = configuredKind == ExternalEditorKind.AutoDetect ? detectedKind : configuredKind;
        var file = location.FilePath ?? string.Empty;
        var hasLine = location.LineNumber > 0;
        var line = Math.Max(1, location.LineNumber);
        var column = Math.Max(1, location.LinePosition);
        var lineText = line.ToString(CultureInfo.InvariantCulture);
        var columnText = column.ToString(CultureInfo.InvariantCulture);
        var resolve = executableResolver ?? ResolveExecutable;

        switch (effectiveKind)
        {
            case ExternalEditorKind.Rider:
            {
                var exe = resolve("rider64.exe") ?? resolve("rider.cmd") ?? resolve("rider") ?? FindKnownRiderExecutable();
                if (exe is not null)
                {
                    var args = hasLine
                        ? $"--line {line} --column {column} \"{file}\""
                        : $"\"{file}\"";
                    string[] argList = hasLine
                        ? ["--line", lineText, "--column", columnText, file]
                        : [file];
                    return new ExternalEditorLaunchSpec(exe, args, UseShellExecute: false, "JetBrains Rider", argList);
                }

                break;
            }
            case ExternalEditorKind.VisualStudioCode:
            {
                var exe = (OperatingSystem.IsWindows() ? resolve("Code.exe") : null) ?? resolve("code.cmd") ?? resolve("code");
                if (exe is not null)
                {
                    var args = hasLine ? $"-g \"{file}:{line}:{column}\"" : $"\"{file}\"";
                    string[] argList = hasLine ? ["-g", $"{file}:{lineText}:{columnText}"] : [file];
                    return new ExternalEditorLaunchSpec(exe, args, UseShellExecute: false, "VS Code", argList);
                }

                var uri = BuildEditorFileUri("vscode", file, hasLine, line, column);
                return new ExternalEditorLaunchSpec(uri, string.Empty, UseShellExecute: true, "VS Code");
            }
            case ExternalEditorKind.Cursor:
            {
                var exe = (OperatingSystem.IsWindows() ? resolve("Cursor.exe") : null) ?? resolve("cursor.cmd") ?? resolve("cursor");
                if (exe is not null)
                {
                    var args = hasLine ? $"-g \"{file}:{line}:{column}\"" : $"\"{file}\"";
                    string[] argList = hasLine ? ["-g", $"{file}:{lineText}:{columnText}"] : [file];
                    return new ExternalEditorLaunchSpec(exe, args, UseShellExecute: false, "Cursor", argList);
                }

                var uri = BuildEditorFileUri("cursor", file, hasLine, line, column);
                return new ExternalEditorLaunchSpec(uri, string.Empty, UseShellExecute: true, "Cursor");
            }
            case ExternalEditorKind.VisualStudio:
            {
                var exe = FindVisualStudioExecutable() ?? resolve("devenv.exe") ?? resolve("devenv");
                if (exe is not null)
                {
                    var args = hasLine
                        ? $"/Edit \"{file}\" /Command \"Edit.GoTo {line}\""
                        : $"/Edit \"{file}\"";
                    string[] argList = hasLine
                        ? ["/Edit", file, "/Command", $"Edit.GoTo {lineText}"]
                        : ["/Edit", file];
                    return new ExternalEditorLaunchSpec(exe, args, UseShellExecute: false, "Visual Studio", argList);
                }

                break;
            }
            case ExternalEditorKind.Custom:
            {
                if (!string.IsNullOrWhiteSpace(customCommand))
                {
                    var trimmed = customCommand.Trim();
                    var exe = trimmed;
                    if (OperatingSystem.IsWindows() &&
                        trimmed.IndexOfAny([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]) < 0 &&
                        !Path.HasExtension(trimmed))
                    {
                        exe = resolve(trimmed + ".exe") ?? resolve(trimmed + ".cmd") ?? resolve(trimmed + ".bat") ?? resolve(trimmed) ?? trimmed;
                    }

                    var template = string.IsNullOrWhiteSpace(customArguments) ? "\"{file}\"" : customArguments;
                    var args = template
                        .Replace("{file}", file, StringComparison.OrdinalIgnoreCase)
                        .Replace("{line}", lineText, StringComparison.OrdinalIgnoreCase)
                        .Replace("{column}", columnText, StringComparison.OrdinalIgnoreCase);
                    return new ExternalEditorLaunchSpec(exe, args, UseShellExecute: false, trimmed);
                }

                break;
            }
            case ExternalEditorKind.CustomUrl:
            {
                if (FormatCustomUrl(customUrlTemplate, location) is { } url)
                {
                    return new ExternalEditorLaunchSpec(url, string.Empty, UseShellExecute: true, "Custom URL");
                }

                break;
            }
            case ExternalEditorKind.AutoDetect:
            case ExternalEditorKind.SystemDefault:
            default:
                break;
        }

        return new ExternalEditorLaunchSpec(file, string.Empty, UseShellExecute: true, "System Default");
    }

    private static string BuildEditorFileUri(string scheme, string filePath, bool hasLine, int line, int column)
    {
        var normalized = filePath.Replace('\\', '/');
        var escaped = Uri.EscapeDataString(normalized)
            .Replace("%2F", "/", StringComparison.OrdinalIgnoreCase)
            .Replace("%3A", ":", StringComparison.OrdinalIgnoreCase);
        if (!escaped.StartsWith('/'))
        {
            escaped = "/" + escaped;
        }

        return hasLine
            ? $"{scheme}://file{escaped}:{line}:{column}"
            : $"{scheme}://file{escaped}";
    }

    private static bool StartProcess(ExternalEditorLaunchSpec spec)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = spec.FileName,
            UseShellExecute = spec.UseShellExecute,
        };
        if (spec is { ArgumentList: { Count: > 0 } argList, UseShellExecute: false })
        {
            foreach (var arg in argList)
            {
                startInfo.ArgumentList.Add(arg);
            }
        }
        else
        {
            startInfo.Arguments = spec.Arguments;
        }

        if (!spec.UseShellExecute)
        {
            startInfo.CreateNoWindow = true;
        }

        using var process = Process.Start(startInfo);
        return process is not null;
    }

    private static bool ContainsControlCharacters(string value)
    {
        foreach (var ch in value)
        {
            if (ch is '\r' or '\n' or '\0')
            {
                return true;
            }
        }

        return false;
    }

    private static string? ResolveExecutable(string fileName)
    {
        try
        {
            var pathEnv = Environment.GetEnvironmentVariable("PATH");
            if (string.IsNullOrWhiteSpace(pathEnv))
            {
                return null;
            }

            foreach (var rawDir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var candidate = Path.Combine(rawDir, fileName);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }
        catch
        {
            // Ignore malformed PATH entries.
        }

        return null;
    }

    private static string? FindKnownRiderExecutable()
    {
        try
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (!string.IsNullOrEmpty(localAppData))
                {
                    var direct = Path.Combine(localAppData, "Programs", "Rider", "bin", "rider64.exe");
                    if (File.Exists(direct))
                    {
                        return direct;
                    }

                    var toolboxDir = Path.Combine(localAppData, "JetBrains", "Toolbox", "scripts");
                    if (Directory.Exists(toolboxDir))
                    {
                        var riderCmd = Path.Combine(toolboxDir, "rider.cmd");
                        if (File.Exists(riderCmd))
                        {
                            return riderCmd;
                        }
                    }
                }
            }
            else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            {
                const string macPath = "/Applications/Rider.app/Contents/MacOS/rider";
                if (File.Exists(macPath))
                {
                    return macPath;
                }
            }
        }
        catch
        {
            // Best-effort discovery only.
        }

        return null;
    }

    private static string? FindVisualStudioExecutable()
    {
        try
        {
            var vsAppIdDir = Environment.GetEnvironmentVariable("VSAPPIDDIR");
            if (!string.IsNullOrWhiteSpace(vsAppIdDir))
            {
                var candidate = Path.Combine(vsAppIdDir, "devenv.exe");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }
        catch
        {
            // Best-effort discovery only.
        }

        return null;
    }

    private static List<string> GetAncestorProcessNames()
    {
        try
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                return GetWindowsAncestorProcessNames();
            }

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            {
                return GetLinuxAncestorProcessNames();
            }
        }
        catch
        {
            // Process discovery is strictly best-effort and must never throw.
        }

        return [];
    }

    private static List<string> GetWindowsAncestorProcessNames()
    {
        var result = new List<string>();
        var snapshot = CreateToolhelp32Snapshot(Th32CsSnapProcess, 0);
        if (snapshot == IntPtr.Zero || snapshot == InvalidHandleValue)
        {
            return result;
        }

        try
        {
            var map = new Dictionary<uint, (uint ParentPid, string ExeFile)>();
            var entry = new ProcessEntry32W
            {
                Size = (uint)Marshal.SizeOf<ProcessEntry32W>(),
            };

            if (Process32FirstW(snapshot, ref entry))
            {
                do
                {
                    map[entry.ProcessId] = (entry.ParentProcessId, entry.ExeFile);
                }
                while (Process32NextW(snapshot, ref entry));
            }

            var currentPid = (uint)Environment.ProcessId;
            var visited = new HashSet<uint> { currentPid };
            for (var depth = 0; depth < MaxAncestorDepth; depth++)
            {
                if (!map.TryGetValue(currentPid, out var current))
                {
                    break;
                }

                var parentPid = current.ParentPid;
                if (parentPid == 0 || !visited.Add(parentPid) || !map.TryGetValue(parentPid, out var parent))
                {
                    break;
                }

                if (!string.IsNullOrWhiteSpace(parent.ExeFile))
                {
                    result.Add(parent.ExeFile);
                }

                currentPid = parentPid;
            }
        }
        finally
        {
            CloseHandle(snapshot);
        }

        return result;
    }

    private static List<string> GetLinuxAncestorProcessNames()
    {
        var result = new List<string>();
        var currentPid = Environment.ProcessId;
        var visited = new HashSet<int> { currentPid };

        for (var depth = 0; depth < MaxAncestorDepth; depth++)
        {
            var statPath = $"/proc/{currentPid}/stat";
            if (!File.Exists(statPath))
            {
                break;
            }

            var text = File.ReadAllText(statPath);
            var openParen = text.IndexOf('(');
            var closeParen = text.LastIndexOf(')');
            if (openParen < 0 || closeParen <= openParen)
            {
                break;
            }

            var remainder = text[(closeParen + 1)..].Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (remainder.Length < 2 || !int.TryParse(remainder[1], out var parentPid) || parentPid <= 0 || !visited.Add(parentPid))
            {
                break;
            }

            var parentStatPath = $"/proc/{parentPid}/stat";
            if (!File.Exists(parentStatPath))
            {
                break;
            }

            var parentText = File.ReadAllText(parentStatPath);
            var pOpen = parentText.IndexOf('(');
            var pClose = parentText.LastIndexOf(')');
            if (pOpen >= 0 && pClose > pOpen)
            {
                result.Add(parentText[(pOpen + 1)..pClose]);
            }

            currentPid = parentPid;
        }

        return result;
    }

    private static bool ContainsIgnoreCase(string? value, string needle)
    {
        return !string.IsNullOrEmpty(value) && value.Contains(needle, StringComparison.OrdinalIgnoreCase);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32FirstW(IntPtr hSnapshot, ref ProcessEntry32W lppe);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32NextW(IntPtr hSnapshot, ref ProcessEntry32W lppe);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry32W
    {
        public uint Size;
        public uint Usage;
        public uint ProcessId;
        public UIntPtr DefaultHeapId;
        public uint ModuleId;
        public uint Threads;
        public uint ParentProcessId;
        public int PriorityClassBase;
        public uint Flags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string ExeFile;
    }
}
