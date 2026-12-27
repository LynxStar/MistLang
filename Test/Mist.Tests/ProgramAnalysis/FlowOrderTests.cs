using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class FlowOrderTests
{
    private readonly ClassType type = Class("Item");

    private static FlowContent View(object root)
    {
        return new FlowContent(FlowGraphBuilder.Build(root));
    }

    [Fact]
    public void EagerConversionsBelongToTheirOccurrenceEvenWhenTheOperandRepeats()
    {
        var source = Literal(type);
        var other = Class("Other");
        var pair = new TupleLiteralExpression(Node(), [source, source], [null, null], new TupleType([other, type]));
        var binary = new BinaryExpression(Node(), source, BinaryOperatorKind.Add, source, type) { ParameterTypes = [type, other] };
        Assert.Equal([other, type], View(pair).Of(pair).Operands.Select(input => input.Target));
        Assert.Equal([type, other], View(binary).Of(binary).Operands.Select(input => input.Target));
    }

    [Fact]
    public void FormattingFinishesEachHoleBeforeReadingTheNext()
    {
        var first = Literal(type);
        var last = Literal(type);
        var text = new InterpolatedStringText("between");
        var line = new InterpolatedStringExpression(Node(), [new InterpolatedStringHole(first), text, new InterpolatedStringHole(last)], type);
        var order = View(line).Of(line).Operands;
        Assert.Equal([OperandUse.Format, OperandUse.Text, OperandUse.Format], order.Select(action => action.Use));
        Assert.Equal([first, text, last], order.Select(action => action.Source));
    }

    [Fact]
    public void ArrayStoresFollowAllocationAndCompleteBeforeTheNextInput()
    {
        var first = Literal(type);
        var last = Literal(type);
        var array = new ArrayLiteralExpression(Node(), type, [first, last], type);
        var order = View(array).Of(array).Operands;
        Assert.Equal<OperandAction>([new OperandAction(OperandUse.Allocate, array), new(OperandUse.StoreElement, first, type, 0),
            new(OperandUse.StoreElement, last, type, 1)], order);
        var sized = new ArrayCreationExpression(Node(), type, first, type);
        Assert.Equal([OperandUse.Read, OperandUse.Allocate], View(sized).Of(sized).Operands.Select(action => action.Use));
    }

    [Fact]
    public void LogicalEdgesChooseOnlyOneRightRead()
    {
        var left = Literal(type);
        var right = Literal(type);
        var both = new BinaryExpression(Node(), left, BinaryOperatorKind.LogicalAnd, right, type);
        var either = new BinaryExpression(Node(), left, BinaryOperatorKind.LogicalOr, right, type);
        Assert.Equal(new GuardedValue(left, GuardResult.Read, GuardResult.False, right), View(both).Of(both).Choice);
        Assert.Equal(new GuardedValue(left, GuardResult.True, GuardResult.Read, right), View(either).Of(either).Choice);
    }

    [Fact]
    public void PresenceOpensThePayloadAndAbsenceChoosesTheFallbackOrSkipsTheCall()
    {
        var left = Literal(type);
        var right = Literal(type);
        var fallback = new CoalesceExpression(Node(), left, right, type);
        var member = new MemberAccessExpression(Node(), left, "Read", type, isConditional: true);
        var call = new InvocationExpression(Node(), member, [right], type, null, [type]);
        Assert.Equal(new GuardedValue(left, GuardResult.Payload, GuardResult.Read, right), View(fallback).Of(fallback).Choice);
        Assert.Equal(new GuardedValue(left, GuardResult.Access, GuardResult.Absent), View(call).Of(call).Choice);
    }
}