using System.Reflection;

namespace Mango.Architecture.Tests;

internal static class SourceTree
{
    public static IReadOnlyDictionary<string, string> Files { get; } = ReadEmbeddedFiles();

    public static IReadOnlyList<Assembly> Services { get; } = [.. Files.Keys
        .Where(path => path.StartsWith("src/Services/", StringComparison.Ordinal)
            && path.EndsWith("/Program.cs", StringComparison.Ordinal))
        .Select(path => Assembly.Load(path.Split('/')[2]))];

    public static IReadOnlyList<Assembly> ServicesAndShared { get; } = [.. Services
        .Concat(Services
            .SelectMany(service => service.GetReferencedAssemblies())
            .Where(name => name.Name!.StartsWith("Mango.", StringComparison.Ordinal))
            .Select(Assembly.Load))
        .Distinct()];

    public static IReadOnlyList<Type> ConcreteTypes { get; } = [.. Services
        .SelectMany(service => service.GetTypes())
        .Where(type => type is { IsAbstract: false, IsInterface: false })];

    public static bool Implements(this Type type, Type openInterface)
        => type.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == openInterface);

    private static Dictionary<string, string> ReadEmbeddedFiles()
    {
        var assembly = typeof(SourceTree).Assembly;

        return assembly.GetManifestResourceNames().ToDictionary(ToRepoPath, name =>
        {
            using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
            return reader.ReadToEnd();
        });
    }

    private static string ToRepoPath(string resourceName)
    {
        var path = resourceName.Replace('\\', '/');

        return path.StartsWith("../../", StringComparison.Ordinal)
            ? path["../../".Length..]
            : $"tests/{path["../".Length..]}";
    }
}
