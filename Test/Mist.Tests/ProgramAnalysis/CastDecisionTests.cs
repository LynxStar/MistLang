using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Expressions;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class CastDecisionTests
{
    [Theory]
    [InlineData("Int32", "Priority", null)]
    [InlineData("Int32", "Priority", 7)]
    [InlineData("Byte", "Priority", null)]
    [InlineData("Int32", "Color", 1)]
    [InlineData("Rival", "Priority", null)]
    [InlineData("Priority", "Wide", null)]
    [InlineData("Counter", "Priority", null)]
    [InlineData("String", "Mixed", "x")]
    [InlineData("Priority", "Priority", null)]
    public void ACastToAnEnumWhoseOperandCouldBePassedToItsUnderlyingType_IsAdmitted(
        string source, string target, object? constant)
    {
        var fixture = new CastAdmissionModel();
        var cast = fixture.Cast(source, target, constant, optionalResult: source != target);

        Assert.Null(CastAnalyzer.Judge(cast, fixture.Built.Interner, CloneConversionRefusals.None));
    }

    [Fact]
    public void TheByteLocalUsedByTheEnumCastAdmitsItsIntegerInitializer()
    {
        var model = new HandBuiltModel();
        var integer = model.Type("Int32");
        var literal = HandBuiltModel.Literal(integer, 1);
        var target = new ValueTarget(literal, integer, model.Type("Byte"), literal.Node, [literal]);

        Assert.Null(Assignability.Judge(target, model.Interner));
    }

    [Fact]
    public void AnOptionalEnumResultCanBeCoalesced()
    {
        var fixture = new CastAdmissionModel();
        var optional = fixture.Built.Interner.GetOrCreateUnionType([fixture.Type("Priority"), fixture.Built.Type("Void")]);

        Assert.Null(OperatorDecision.Coalescing(optional, assigns: false));
    }

    [Theory]
    [InlineData("Reading", "Feet", null, "Meters")]
    [InlineData("Reading", "Yards", null, "Meters")]
    [InlineData("Counter", "Fathoms", null, "Double")]
    [InlineData("Priority", "Fathoms", null, "Double")]
    [InlineData("Int32", "Crate", 2, "Byte")]
    [InlineData("Int32", "Bin", 2, "Byte")]
    [InlineData("Tally", "Int64", null, "Tally")]
    public void ACastWhoseOperandCouldBePassedToTheOperatorItCalls_IsAdmitted(
        string source, string target, object? constant, string parameter)
    {
        var fixture = new CastAdmissionModel();
        var cast = fixture.Cast(source, target, constant, parameter);

        Assert.Null(CastAnalyzer.Judge(cast, fixture.Built.Interner, CloneConversionRefusals.None));
    }

    [Theory]
    [InlineData("Int32", "UInt64", 2)]
    [InlineData("Int64", "UInt64", 2L)]
    [InlineData("Int32", "SmallAdult", 20)]
    [InlineData("Int32", "Byte?", 2)]
    public void ACastOfAnIntegerConstantTheTargetTypeHolds_IsAdmitted(string source, string target, object constant)
    {
        var fixture = new CastAdmissionModel();

        Assert.Null(CastAnalyzer.Judge(fixture.Cast(source, target, constant), fixture.Built.Interner, CloneConversionRefusals.None));
    }

    [Fact]
    public void ACastOfANegatedIntegerConstantTheTargetTypeHolds_IsAdmitted()
    {
        var model = new HandBuiltModel();
        var integer = model.Type("Int32");
        var target = model.Type("SByte");
        var literal = HandBuiltModel.Literal(integer, 1);
        var negated = new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.Negate, literal, integer);
        var cast = new CastExpression(HandBuiltModel.Node(), negated, target, [], target);

        Assert.Null(CastAnalyzer.Judge(cast, model.Interner, CloneConversionRefusals.None));
    }
}