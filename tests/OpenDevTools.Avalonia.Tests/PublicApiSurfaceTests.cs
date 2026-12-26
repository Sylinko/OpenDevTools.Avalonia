using System.Diagnostics.CodeAnalysis;
using System.Reflection;

namespace OpenDevTools.Avalonia.Tests;

[TestFixture]
public class PublicApiSurfaceTests
{
    [Test]
    public void InternalSettingsEnums_AreNotPublic()
    {
        var assembly = typeof(DevTools).Assembly;
        string[] internalEnumNames =
        [
            "OpenDevTools.Avalonia.DevToolsDensity",
            "OpenDevTools.Avalonia.DevToolsThemePreference",
            "OpenDevTools.Avalonia.ExternalEditorKind",
            "OpenDevTools.Avalonia.TimelineWheelMode",
        ];

        foreach (var fullName in internalEnumNames)
        {
            var type = assembly.GetType(fullName, throwOnError: false);
            Assert.That(type, Is.Not.Null, $"Expected internal enum {fullName} to exist.");
            Assert.That(type?.IsEnum, Is.True, $"Expected {fullName} to be an enum.");
            Assert.That(type?.IsPublic, Is.False, $"Expected {fullName} to be internal, not public.");
        }
    }

    [Test]
    public void PublicEnums_HaveNoOrphanedTypes()
    {
        var assembly = typeof(DevTools).Assembly;
        var publicTypes = assembly.GetExportedTypes()
            .Where(static t => !string.Equals(t.Namespace, "CompiledAvaloniaXaml", StringComparison.Ordinal))
            .ToArray();

        var publicEnums = publicTypes.Where(static t => t.IsEnum).ToArray();
        Assert.That(publicEnums, Is.Not.Empty);

        var referencedTypes = new HashSet<Type>();
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        foreach (var type in publicTypes)
        {
            if (type.IsEnum)
            {
                continue;
            }

            if (type.BaseType is { } baseType)
            {
                CollectTypeReferences(baseType, referencedTypes);
            }

            foreach (var iface in type.GetInterfaces())
            {
                CollectTypeReferences(iface, referencedTypes);
            }

            foreach (var field in type.GetFields(flags))
            {
                if (field.IsPublic || field.IsFamily || field.IsFamilyOrAssembly)
                {
                    CollectTypeReferences(field.FieldType, referencedTypes);
                }
            }

            foreach (var prop in type.GetProperties(flags))
            {
                var getter = prop.GetMethod;
                var setter = prop.SetMethod;
                if (IsExternallyVisible(getter) || IsExternallyVisible(setter))
                {
                    CollectTypeReferences(prop.PropertyType, referencedTypes);
                }
            }

            foreach (var ctor in type.GetConstructors(flags))
            {
                if (IsExternallyVisible(ctor))
                {
                    foreach (var param in ctor.GetParameters())
                    {
                        CollectTypeReferences(param.ParameterType, referencedTypes);
                    }
                }
            }

            foreach (var method in type.GetMethods(flags))
            {
                if (IsExternallyVisible(method))
                {
                    CollectTypeReferences(method.ReturnType, referencedTypes);
                    foreach (var param in method.GetParameters())
                    {
                        CollectTypeReferences(param.ParameterType, referencedTypes);
                    }
                }
            }

            foreach (var evt in type.GetEvents(flags))
            {
                if (IsExternallyVisible(evt.AddMethod) || IsExternallyVisible(evt.RemoveMethod))
                {
                    if (evt.EventHandlerType is { } handlerType)
                    {
                        CollectTypeReferences(handlerType, referencedTypes);
                    }
                }
            }
        }

        var orphanedEnums = publicEnums
            .Where(enumType => !referencedTypes.Contains(enumType))
            .Select(static enumType => enumType.FullName)
            .ToArray();

        Assert.That(orphanedEnums, Is.Empty, $"Found orphaned public enum(s): {string.Join(", ", orphanedEnums)}");
    }

    [Test]
    public void AttachDevTools_HasRequiresUnreferencedCodeAttribute()
    {
        var method = typeof(DevTools).GetMethod(nameof(DevTools.AttachDevTools), BindingFlags.Public | BindingFlags.Static);
        Assert.That(method, Is.Not.Null);

        var attribute = method?.GetCustomAttribute<RequiresUnreferencedCodeAttribute>();
        Assert.That(attribute, Is.Not.Null);
        Assert.That(attribute?.Message, Does.Contain("#if DEBUG"));
    }

    [Test]
    public void AiExportOptions_ExtraSensitiveKeys_IsReadOnlyListProperty()
    {
        var property = typeof(AiExportOptions).GetProperty(nameof(AiExportOptions.ExtraSensitiveKeys), BindingFlags.Public | BindingFlags.Instance);
        Assert.That(property, Is.Not.Null);
        Assert.That(property?.PropertyType, Is.EqualTo(typeof(IList<string>)));
        Assert.That(property?.SetMethod, Is.Null);

        var options = new AiExportOptions
        {
            ExtraSensitiveKeys = { "ApiKey", "SessionToken" },
        };
        Assert.That(options.ExtraSensitiveKeys, Is.EqualTo(new[] { "ApiKey", "SessionToken" }));
    }

    private static bool IsExternallyVisible(MethodBase? method) =>
        method is not null && (method.IsPublic || method.IsFamily || method.IsFamilyOrAssembly);

    private static void CollectTypeReferences(Type type, HashSet<Type> target)
    {
        if (type.IsByRef || type.IsArray || type.IsPointer)
        {
            if (type.GetElementType() is { } elementType)
            {
                CollectTypeReferences(elementType, target);
            }

            return;
        }

        target.Add(type);

        if (type.IsGenericType)
        {
            target.Add(type.GetGenericTypeDefinition());
            foreach (var arg in type.GetGenericArguments())
            {
                CollectTypeReferences(arg, target);
            }
        }
    }
}
