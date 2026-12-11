using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class RefinedFloatingZeroTests
{
    [Fact]
    public void SingleZero_IsAdmittedAtTheIncludedBoundary()
    {
        Assert.True(AdmitsZero("Single", ComparisonKind.GreaterThanOrEqual, 0f));
    }

    [Fact]
    public void SingleZero_IsRefusedAtTheExcludedBoundary()
    {
        Assert.False(AdmitsZero("Single", ComparisonKind.GreaterThan, 0f));
    }

    [Fact]
    public void DecimalZero_IsAdmittedAtTheIncludedBoundary()
    {
        Assert.True(AdmitsZero("Decimal", ComparisonKind.GreaterThanOrEqual, 0m));
    }

    [Fact]
    public void DecimalZero_IsRefusedAtTheExcludedBoundary()
    {
        Assert.False(AdmitsZero("Decimal", ComparisonKind.GreaterThan, 0m));
    }

    private static bool AdmitsZero(string name, ComparisonKind comparison, object bound)
    {
        var refine = new HandBuiltRefinements();
        var primitive = refine.Built.Type(name);
        primitive.Modifiers = new MemberModifiers { IsIntrinsic = true };
        var type = refine.Refine(primitive, comparison, bound);
        return RefinedZero.IsAdmitted(type);
    }
}