using System.Reflection;
using Gddd.Pricing.Application;
using Gddd.Pricing.Domain;

namespace Gddd.Pricing.Unit.Tests;

/// <summary>Tiền và hệ số không đi qua số thực dấu phẩy động (CLAUDE.md: tiền là số nguyên đồng).</summary>
public sealed class NoFloatingPointTests
{
    public static TheoryData<string> Assemblies => new()
    {
        typeof(ReferencePriceCalculator).Assembly.GetName().Name!,
        typeof(IPricingReadStore).Assembly.GetName().Name!,
        typeof(Infrastructure.PricingDbContext).Assembly.GetName().Name!,
    };

    [Theory]
    [MemberData(nameof(Assemblies))]
    public void No_public_member_uses_float_or_double(string assemblyName)
    {
        var assembly = Assembly.Load(assemblyName);
        var offenders = new List<string>();
        foreach (var type in assembly.GetTypes().Where(t => t.IsPublic || t.IsNestedPublic))
        {
            foreach (var member in type.GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                var types = member switch
                {
                    PropertyInfo p => [p.PropertyType],
                    FieldInfo f => [f.FieldType],
                    MethodInfo m => m.GetParameters().Select(x => x.ParameterType).Append(m.ReturnType).ToArray(),
                    ConstructorInfo c => c.GetParameters().Select(x => x.ParameterType).ToArray(),
                    _ => Array.Empty<Type>(),
                };
                if (types.Any(IsFloating))
                {
                    offenders.Add(type.FullName + "." + member.Name);
                }
            }
        }

        Assert.Empty(offenders);
    }

    private static bool IsFloating(Type t)
    {
        var u = Nullable.GetUnderlyingType(t) ?? t;
        return u == typeof(float) || u == typeof(double) || u == typeof(Half);
    }
}
