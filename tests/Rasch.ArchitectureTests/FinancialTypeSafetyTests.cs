using System.Reflection;
using System.Runtime.CompilerServices;
using Shouldly;

namespace Rasch.ArchitectureTests;

public sealed class FinancialTypeSafetyTests
{
    private const BindingFlags AllDeclared =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private static readonly Type[] FloatingPointTypes = [typeof(float), typeof(double), typeof(Half)];

    [Fact]
    public void ProductionCode_DeclaresNoFloatingPointFieldsPropertiesOrSignatures()
    {
        List<string> violations = [];

        foreach (Type type in RaschAssemblies.Production.SelectMany(a => a.Assembly.GetTypes()))
        {
            if (type.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false))
            {
                continue;
            }

            violations.AddRange(type.GetFields(AllDeclared)
                .Where(f => !f.IsDefined(typeof(CompilerGeneratedAttribute), false) && IsFloatingPoint(f.FieldType))
                .Select(f => $"{type.FullName}.{f.Name} (field)"));

            violations.AddRange(type.GetProperties(AllDeclared)
                .Where(p => IsFloatingPoint(p.PropertyType))
                .Select(p => $"{type.FullName}.{p.Name} (property)"));

            foreach (MethodInfo method in type.GetMethods(AllDeclared).Where(m => !m.IsSpecialName))
            {
                if (IsFloatingPoint(method.ReturnType) || method.GetParameters().Any(p => IsFloatingPoint(p.ParameterType)))
                {
                    violations.Add($"{type.FullName}.{method.Name} (method signature)");
                }
            }
        }

        violations.ShouldBeEmpty(string.Join(Environment.NewLine, violations));
    }

    private static bool IsFloatingPoint(Type type)
    {
        Type underlying = Nullable.GetUnderlyingType(type) ?? type;
        return FloatingPointTypes.Contains(underlying);
    }
}
