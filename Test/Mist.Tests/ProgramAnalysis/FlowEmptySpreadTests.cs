using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class FlowEmptySpreadTests
{
    [Theory]
    [InlineData("call", 0)]
    [InlineData("call", 1)]
    [InlineData("construction", 0)]
    [InlineData("initialized construction", 1)]
    public void AnEmptySpreadIsEvaluatedAmongTheArgumentsItIsWrittenBetween(string shape, int before)
    {
        var type = Class("Bag");
        var argument = Literal(type);
        var operand = Literal(new TupleType([]));
        var spreads = new[] { new EmptySpread(before, new SpreadExpression(Node(), operand, operand.Type)) };
        Expression root = shape == "call"
            ? new InvocationExpression(Node(), Literal(type), [argument], type, null, null) { EmptySpreads = spreads }
            : new NewExpression(
                Node(), type, [argument], null,
                shape == "construction" ? [] : [new ObjectInitializerAssignment(Node(), "Size", Literal(type), type)], null)
            { EmptySpreads = spreads };

        var evaluated = FlowGraphBuilder.Build(root).Blocks.SelectMany(block => block.Steps)
            .Where(step => step.Kind == FlowStepKind.Evaluate).Select(step => step.Node)
            .Where(node => ReferenceEquals(node, argument) || ReferenceEquals(node, operand)).ToList();

        Assert.Equal(before == 0 ? [operand, argument] : [argument, operand], evaluated);
    }
}