using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class RefinedFloatingZeroTests
{
    [Theory]
    [MemberData(nameof(ZeroBounds))]
    public void FloatingZero_IsAdmittedAtTheIncludedBoundary(string name, object bound)
    {
        Assert.True(AdmitsZero(name, ComparisonKind.GreaterThanOrEqual, bound));
    }

    [Theory]
    [MemberData(nameof(ZeroBounds))]
    public void FloatingZero_IsRefusedAtTheExcludedBoundary(string name, object bound)
    {
        Assert.False(AdmitsZero(name, ComparisonKind.GreaterThan, bound));
    }

    public static TheoryData<string, object> ZeroBounds => new()
    {
        { "Single", 0f },
        { "Decimal", 0m },
    };

    private static bool AdmitsZero(string name, ComparisonKind comparison, object bound)
    {
        var refine = new HandBuiltRefinements();
        var primitive = refine.Built.Type(name);
        primitive.Modifiers = new MemberModifiers { IsIntrinsic = true };
        var type = refine.Refine(primitive, comparison, bound);
        return RefinedZero.IsAdmitted(type);
    }
}