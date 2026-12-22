using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Model.Expressions;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class NegatedConstantDecisionTests
{
    public static IEnumerable<object?[]> Negations()
    {
        yield return ["Int32", "Int32", int.MinValue, null];
        yield return ["Int32", "Int32", int.MinValue + 1, (long)int.MaxValue];
        yield return ["Int32", "Int32", int.MaxValue, (long)int.MinValue + 1];
        yield return ["Int32", "Int64", int.MinValue, 2147483648L];
        yield return ["SByte", "SByte", sbyte.MinValue, null];
        yield return ["SByte", "SByte", sbyte.MaxValue, (long)sbyte.MinValue + 1];
        yield return ["Int16", "Int16", short.MinValue, null];
        yield return ["Int64", "Int64", long.MinValue, null];
        yield return ["Int64", "Int64", long.MinValue + 1, long.MaxValue];
    }

    [Theory]
    [MemberData(nameof(Negations))]
    public void ANegationIsAConstantOnlyWhileItStaysInItsOwnType(string operandType, string resultType, object operand, long? expected)
    {
        var h = new HandBuiltRefinements();
        var negation = new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.Negate, h.Literal(operand, h.Built.Type(operandType)), h.Built.Type(resultType));

        Assert.Equal(expected, Requirement.Constant(negation));
    }

    [Fact]
    public void ANegationOfANegationThatLeftItsTypeIsNoConstantEither()
    {
        var h = new HandBuiltRefinements();
        var inner = new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.Negate, h.Literal(int.MinValue), h.Int);
        var outer = new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.Negate, inner, h.Int);

        Assert.Null(Requirement.Constant(outer));
    }
}