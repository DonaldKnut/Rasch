namespace Rasch.ArchitectureTests;

/// <summary>
/// Allowed dependency directions between Rasch assemblies:
/// SharedKernel depends on nothing; Contracts depend only on SharedKernel; module internals may use building blocks,
/// their own Contracts and other modules' Contracts, but never another module's internals.
/// </summary>
internal static class ModuleDependencyRules
{
    private static readonly string[] ForbiddenFrameworksForPureAssemblies =
    [
        "Microsoft.EntityFrameworkCore",
        "Microsoft.AspNetCore",
        "Npgsql",
        "RabbitMQ.Client",
        "StackExchange.Redis",
    ];

    public static IReadOnlyList<string> FindViolations(string assemblyName, IEnumerable<string> referencedAssemblyNames)
    {
        AssemblyKind kind = RaschAssemblies.KindOf(assemblyName);
        string? module = RaschAssemblies.ModuleOf(assemblyName);
        var violations = new List<string>();

        foreach (string reference in referencedAssemblyNames)
        {
            if (!reference.StartsWith("Rasch.", StringComparison.Ordinal))
            {
                if (kind is AssemblyKind.SharedKernel or AssemblyKind.ModuleContracts
                    && ForbiddenFrameworksForPureAssemblies.Any(f => reference.StartsWith(f, StringComparison.Ordinal)))
                {
                    violations.Add($"{assemblyName} must stay infrastructure-free but references {reference}.");
                }

                continue;
            }

            AssemblyKind referenceKind = RaschAssemblies.KindOf(reference);
            string? referenceModule = RaschAssemblies.ModuleOf(reference);

            bool allowed = kind switch
            {
                AssemblyKind.SharedKernel => false,
                AssemblyKind.ModuleContracts => referenceKind == AssemblyKind.SharedKernel,
                AssemblyKind.BuildingBlock => referenceKind is AssemblyKind.SharedKernel or AssemblyKind.BuildingBlock,
                AssemblyKind.ModuleInternals => referenceKind is AssemblyKind.SharedKernel or AssemblyKind.BuildingBlock or AssemblyKind.ModuleContracts
                    || (referenceKind == AssemblyKind.ModuleInternals && referenceModule == module),
                AssemblyKind.Host => referenceKind != AssemblyKind.Host,
                _ => false,
            };

            if (!allowed)
            {
                violations.Add($"{assemblyName} ({kind}) must not reference {reference} ({referenceKind}).");
            }
        }

        return violations;
    }
}
