// The scope of what an arm's pattern introduces is asserted here because no sample can carry it, for
// the reason PatternResolutionTests gives.

using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class SwitchExpressionResolutionTests
{
    private readonly BindingFragments f = new();

    public SwitchExpressionResolutionTests()
    {
        _ = f.Local("n", f.Built.Type("Int32"));
        _ = f.Local("u", UnknownType.Instance);
    }

    [Fact]
    public void ASwitchExpression_TakesTheTypeItsArmsAgreeOn()
    {
        var expression = f.BindPostfix("""n switch { 1 => "one", _ => "many" }""");

        Assert.Equal("Standard.String", expression.Type.FullyQualifiedName);
    }

    [Fact]
    public void ArmsThatDisagree_HaveNoCommonType()
    {
        _ = f.BindPostfix("""n switch { 1 => "one", _ => 2 }""");

        _ = Assert.Single(f.Errors("MIST0347"));
    }

    [Fact]
    public void ATargetType_RelievesTheArmsOfAgreeing()
    {
        _ = f.BindStatement("""string label = n switch { 1 => "one", _ => 2 };""");

        Assert.Empty(f.Errors("MIST0347"));
    }

    [Fact]
    public void ASwitchWithNoArms_IsReported()
    {
        _ = f.BindPostfix("n switch { }");

        _ = Assert.Single(f.Errors("MIST0346"));
    }

    [Fact]
    public void AnArmWhoseResultFailed_DoesNotAlsoReportDisagreement()
    {
        _ = f.BindPostfix("n switch { int i => 0, _ => i }");

        _ = Assert.Single(f.Errors("MIST0296"));
        Assert.Empty(f.Errors("MIST0347"));
    }

    [Fact]
    public void ArmsAreKeptInSourceOrder()
    {
        var expression = SwitchIn("""n switch { < 0 => "neg", 0 => "zero", _ => "pos" }""");

        Assert.Equal(3, expression.Arms.Count);
        Assert.Equal(ComparisonKind.LessThan, Assert.IsType<ComparisonPattern>(expression.Arms[0].Pattern).Kind);
        Assert.Equal(ComparisonKind.Equal, Assert.IsType<ComparisonPattern>(expression.Arms[1].Pattern).Kind);
        _ = Assert.IsType<CatchAllPattern>(expression.Arms[2].Pattern);
    }

    [Fact]
    public void AGuardIsRecordedOnlyWhereOneIsWritten()
    {
        var expression = SwitchIn("u switch { int i when i > 5 => 1, _ => 0 }");

        Assert.NotNull(expression.Arms[0].Guard);
        Assert.Null(expression.Arms[1].Guard);
    }

    [Fact]
    public void CombinatorsWorkInArmPosition()
    {
        var expression = SwitchIn("""n switch { 1 or 3 or 5 => "odd", > 0 and < 100 => "small", _ => "other" }""");

        Assert.Equal(3, Assert.IsType<DisjunctionPattern>(expression.Arms[0].Pattern).Operands.Count);
        Assert.Equal(2, Assert.IsType<ConjunctionPattern>(expression.Arms[1].Pattern).Operands.Count);
    }

    [Fact]
    public void AnArmWhosePatternCannotBind_ParksTheWholeSwitch()
    {
        _ = Assert.IsType<UnresolvedExpression>(f.BindPostfix("u switch { (0, 0) => 1, _ => 0 }"));
    }

    [Fact]
    public void AnArmsBinding_IsReadableInItsOwnResult()
    {
        _ = f.BindPostfix("u switch { int i => i, _ => 0 }");

        Assert.Empty(f.Errors("MIST0296"));
    }

    [Fact]
    public void AnArmsBinding_IsReadableInItsOwnGuard()
    {
        _ = f.BindPostfix("u switch { int i when i > 5 => 1, _ => 0 }");

        Assert.Empty(f.Errors("MIST0296"));
    }

    [Fact]
    public void AnArmsBinding_IsNotReadableInASiblingArm()
    {
        _ = f.BindPostfix("u switch { int i => 0, _ => i }");

        _ = Assert.Single(f.Errors("MIST0296"));
    }

    [Fact]
    public void AnArmsBinding_IsNotReadableInASiblingGuard()
    {
        _ = f.BindPostfix("u switch { int i => 0, string s when i > 5 => 1, _ => 2 }");

        _ = Assert.Single(f.Errors("MIST0296"));
    }

    [Fact]
    public void AnArmsBinding_IsNotReadableAfterTheSwitch()
    {
        _ = f.BindStatements("var label = u switch { int i => 0, _ => 1 }; var probe = i;");

        _ = Assert.Single(f.Errors("MIST0296"));
    }

    [Fact]
    public void SiblingArms_MayReuseABindingName()
    {
        _ = f.BindPostfix("u switch { int i => i, string i => 0, _ => 1 }");

        Assert.Empty(f.Errors("MIST0367"));
        Assert.Empty(f.Errors("MIST0296"));
    }

    [Fact]
    public void ABindingUnderAnArmsDisjunction_IsStillRefused()
    {
        _ = f.BindPostfix("u switch { int i or string => 0, _ => 1 }");

        _ = Assert.Single(f.Errors("MIST0348"));
    }

    private SwitchExpression SwitchIn(string statement)
    {
        return Assert.IsType<SwitchExpression>(f.BindPostfix(statement));
    }
}