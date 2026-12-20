using System.Collections.Concurrent;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace OpenDevTools.Avalonia.Services.SourceMapping;

/// <summary>
/// Resolves source locations for user-defined C# types by inspecting Portable PDB sequence points
/// (side-by-side <c>.pdb</c> or embedded Portable PDB) without adding external dependencies.
/// </summary>
internal sealed class PdbTypeSourceLocator : ISourceLocator
{
    private static readonly string[] SkippedAssemblyPrefixes =
    [
        "Avalonia",
        "System",
        "Microsoft",
        "SkiaSharp",
        "HarfBuzzSharp",
        "MicroCom",
        "Tmds.",
        "NUnit",
        "netstandard",
        "mscorlib",
    ];

    private readonly ConcurrentDictionary<Type, SourceLocation?> _typeCache = new();

    public SourceLocation? Locate(object target)
    {
        var type = target.GetType();
        return _typeCache.GetOrAdd(type, ResolveTypeSource);
    }

    public SourceLocation? LocateResource(IResourceDictionary dictionary, object key)
    {
        return null;
    }

    private static SourceLocation? ResolveTypeSource(Type type)
    {
        try
        {
            if (ShouldSkipAssembly(type.Assembly))
            {
                return null;
            }

            var assemblyLocation = type.Assembly.Location;
            if (string.IsNullOrEmpty(assemblyLocation) || !File.Exists(assemblyLocation))
            {
                return null;
            }

            var candidates = CollectCandidateMethods(type);
            if (candidates.Count == 0)
            {
                return null;
            }

            var sideBySidePdb = Path.ChangeExtension(assemblyLocation, ".pdb");
            if (File.Exists(sideBySidePdb))
            {
                try
                {
                    using var stream = new FileStream(sideBySidePdb, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    using var provider = MetadataReaderProvider.FromPortablePdbStream(stream);
                    return FindBestSourceLocation(provider.GetMetadataReader(), candidates);
                }
                catch (BadImageFormatException)
                {
                    // Fall through to inspect any embedded Portable PDB (e.g. if a Windows PDB sits beside the DLL).
                }
            }

            using var peStream = new FileStream(assemblyLocation, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var peReader = new PEReader(peStream);
            foreach (var entry in peReader.ReadDebugDirectory())
            {
                if (entry.Type == DebugDirectoryEntryType.EmbeddedPortablePdb)
                {
                    using var embeddedProvider = peReader.ReadEmbeddedPortablePdbDebugDirectoryData(entry);
                    return FindBestSourceLocation(embeddedProvider.GetMetadataReader(), candidates);
                }
            }

            return null;
        }
        catch (Exception ex) when (ex is BadImageFormatException or IOException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException or UriFormatException)
        {
            return null;
        }
    }

    private static bool ShouldSkipAssembly(Assembly assembly)
    {
        var name = assembly.GetName().Name;
        if (string.IsNullOrEmpty(name))
        {
            return true;
        }

        // Allow OpenDevTools.Avalonia.Tests (and any host app/library) to resolve C# types cleanly.
        if (string.Equals(name, "OpenDevTools.Avalonia.Tests", StringComparison.Ordinal))
        {
            return false;
        }

        foreach (var prefix in SkippedAssemblyPrefixes)
        {
            if (string.Equals(name, prefix, StringComparison.Ordinal) ||
                name.StartsWith(prefix + ".", StringComparison.Ordinal) ||
                (prefix.EndsWith('.') && name.StartsWith(prefix, StringComparison.Ordinal)))
            {
                return true;
            }
        }

        return false;
    }

    private static List<MethodBase> CollectCandidateMethods(Type type)
    {
        const BindingFlags Flags = BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var candidates = new List<MethodBase>();

        var constructors = type.GetConstructors(Flags);
        Array.Sort(constructors, static (left, right) => left.GetParameters().Length.CompareTo(right.GetParameters().Length));
        candidates.AddRange(constructors);

        var methods = type.GetMethods(Flags);
        foreach (var method in methods)
        {
            if (!method.IsSpecialName)
            {
                candidates.Add(method);
            }
        }

        foreach (var method in methods)
        {
            if (method.IsSpecialName)
            {
                candidates.Add(method);
            }
        }

        return candidates;
    }

    private static SourceLocation? FindBestSourceLocation(MetadataReader pdbReader, List<MethodBase> candidates)
    {
        SourceLocation? generatedFallback = null;

        foreach (var method in candidates)
        {
            var token = method.MetadataToken;
            if ((token & 0x00FFFFFF) == 0)
            {
                continue;
            }

            MethodDebugInformation debugInfo;
            try
            {
                var methodHandle = MetadataTokens.MethodDefinitionHandle(token);
                debugInfo = pdbReader.GetMethodDebugInformation(methodHandle);
            }
            catch
            {
                continue;
            }

            foreach (var sp in debugInfo.GetSequencePoints())
            {
                if (sp.IsHidden || sp.Document.IsNil)
                {
                    continue;
                }

                string docPath;
                try
                {
                    var document = pdbReader.GetDocument(sp.Document);
                    docPath = pdbReader.GetString(document.Name);
                }
                catch
                {
                    continue;
                }

                if (string.IsNullOrEmpty(docPath) || !File.Exists(docPath))
                {
                    continue;
                }

                var fullPath = Path.GetFullPath(docPath);
                var location = new SourceLocation(
                    docPath,
                    new Uri(fullPath),
                    sp.StartLine,
                    sp.StartColumn,
                    SourceOriginKind.CSharp);

                if (IsGeneratedOrObjPath(docPath))
                {
                    generatedFallback ??= location;
                    continue;
                }

                return location;
            }
        }

        return generatedFallback;
    }

    private static bool IsGeneratedOrObjPath(string path)
    {
        return path.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase) ||
               path.EndsWith(".g.i.cs", StringComparison.OrdinalIgnoreCase) ||
               path.Contains("\\obj\\", StringComparison.OrdinalIgnoreCase) ||
               path.Contains("/obj/", StringComparison.OrdinalIgnoreCase);
    }
}
