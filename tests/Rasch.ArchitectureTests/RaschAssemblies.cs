using System.Reflection;

namespace Rasch.ArchitectureTests;

internal enum AssemblyKind
{
    SharedKernel,
    BuildingBlock,
    Host,
    ModuleContracts,
    ModuleInternals,
}

internal sealed record RaschAssembly(Assembly Assembly, string Name, AssemblyKind Kind, string? Module);

internal static class RaschAssemblies
{
    private const string Prefix = "Rasch.";

    public static IReadOnlyList<RaschAssembly> Production { get; } = Load();

    public static RaschAssembly Classify(Assembly assembly)
    {
        string name = assembly.GetName().Name!;
        return new RaschAssembly(assembly, name, KindOf(name), ModuleOf(name));
    }

    public static AssemblyKind KindOf(string assemblyName) => assemblyName switch
    {
        "Rasch.SharedKernel" => AssemblyKind.SharedKernel,
        "Rasch.Infrastructure" => AssemblyKind.BuildingBlock,
        "Rasch.Api" or "Rasch.Worker" => AssemblyKind.Host,
        _ when assemblyName.EndsWith(".Contracts", StringComparison.Ordinal) => AssemblyKind.ModuleContracts,
        _ => AssemblyKind.ModuleInternals,
    };

    public static string? ModuleOf(string assemblyName) => KindOf(assemblyName) switch
    {
        AssemblyKind.ModuleContracts => assemblyName[Prefix.Length..^".Contracts".Length],
        AssemblyKind.ModuleInternals => assemblyName[Prefix.Length..],
        _ => null,
    };

    private static List<RaschAssembly> Load() =>
        Directory.GetFiles(AppContext.BaseDirectory, "Rasch.*.dll")
            .Select(Path.GetFileNameWithoutExtension)
            .Where(name => name is not null && !name.EndsWith("Tests", StringComparison.Ordinal))
            .Select(name => Classify(Assembly.Load(name!)))
            .ToList();
}
