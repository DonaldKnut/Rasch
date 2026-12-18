using Shouldly;

namespace Rasch.ArchitectureTests;

public sealed class ModuleBoundaryTests
{
    [Fact]
    public void ProductionAssemblies_AreDiscovered()
    {
        RaschAssemblies.Production.Select(a => a.Name).ShouldContain("Rasch.SharedKernel");
        RaschAssemblies.Production.Select(a => a.Name).ShouldContain("Rasch.Ledger");
        RaschAssemblies.Production.Select(a => a.Name).ShouldContain("Rasch.Identity");
        RaschAssemblies.Production.Select(a => a.Name).ShouldContain("Rasch.Merchants");
        RaschAssemblies.Production.Select(a => a.Name).ShouldContain("Rasch.Identity.Contracts");
        RaschAssemblies.Production.Select(a => a.Name).ShouldContain("Rasch.Merchants.Contracts");
    }

    [Fact]
    public void ProductionAssemblies_RespectModuleBoundaries()
    {
        List<string> violations = RaschAssemblies.Production
            .SelectMany(a => ModuleDependencyRules.FindViolations(
                a.Name,
                a.Assembly.GetReferencedAssemblies().Select(r => r.Name!)))
            .ToList();

        violations.ShouldBeEmpty(string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void Rule_RejectsModuleReferencingAnotherModulesInternals()
    {
        ModuleDependencyRules.FindViolations("Rasch.Payments", ["Rasch.Ledger"]).ShouldNotBeEmpty();
    }

    [Fact]
    public void Rule_AllowsModuleReferencingAnotherModulesContracts()
    {
        ModuleDependencyRules.FindViolations("Rasch.Payments", ["Rasch.Ledger.Contracts", "Rasch.Infrastructure", "Rasch.SharedKernel"]).ShouldBeEmpty();
    }

    [Fact]
    public void Rule_RejectsContractsReferencingInternalsOrInfrastructure()
    {
        ModuleDependencyRules.FindViolations("Rasch.Ledger.Contracts", ["Rasch.Ledger"]).ShouldNotBeEmpty();
        ModuleDependencyRules.FindViolations("Rasch.Ledger.Contracts", ["Rasch.Infrastructure"]).ShouldNotBeEmpty();
        ModuleDependencyRules.FindViolations("Rasch.Ledger.Contracts", ["Microsoft.EntityFrameworkCore"]).ShouldNotBeEmpty();
    }

    [Fact]
    public void Rule_RejectsSharedKernelReferencingAnythingInRasch()
    {
        ModuleDependencyRules.FindViolations("Rasch.SharedKernel", ["Rasch.Infrastructure"]).ShouldNotBeEmpty();
    }

    [Fact]
    public void Rule_RejectsBuildingBlocksReferencingModules()
    {
        ModuleDependencyRules.FindViolations("Rasch.Infrastructure", ["Rasch.Ledger"]).ShouldNotBeEmpty();
    }
}
