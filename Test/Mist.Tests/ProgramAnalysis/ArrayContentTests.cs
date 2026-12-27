using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ArrayContentTests
{
    private readonly HandBuiltModel model = new();

    private static StepContent Content(object site)
    {
        return new FlowContent(CloneDerivation.Empty, FlowGraphBuilder.Build(site)).Of(site);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ElementCapturePrecedesTheSingleSizeReadAndSuppliesTheStamp(bool stack)
    {
        var integer = model.Type("Int32");
        var cell = Struct("Cell");
        var slot = new TypeParameter("N", 0, new Scope(null), cell) { IsDependent = true, Domain = integer };
        cell.TypeParametersList.Add(slot);
        var argument = new SlotCapture("n", integer, integer, Literal(integer, 4L), 0);
        var size = Literal(integer, 2L);
        var length = new SlotCapture("length", integer, integer, size, 1);
        var element = new ConstructedType(cell, [argument.Value]);
        var sequence = new ConstructedType(model.Type(stack ? "Span<,>" : "Array<,>"), [element, length.Value]);
        Expression allocation = stack
            ? new StackallocExpression(Node(), element, size, sequence) { Captures = [argument, length] }
            : new ArrayCreationExpression(Node(), element, size, sequence) { Captures = [argument, length] };

        var actions = Content(allocation).Operands;

        Assert.Equal([OperandUse.Capture, OperandUse.Read, OperandUse.Allocate, OperandUse.Stamp], actions.Select(action => action.Use));
        Assert.Equal([argument, size, allocation, argument.Value], actions.Select(action => action.Source));
        Assert.Same(slot, actions[^1].Target);
    }

    [Fact]
    public void OmittedRangeStartLeavesTheEndInTheSecondPosition()
    {
        var bound = Literal(model.Type("Int32"), 2L);
        var range = new RangeExpression(Node(), null, bound, model.Type("Range"));

        var only = Assert.Single(Content(range).Operands);

        Assert.Same(bound, only.Source);
        Assert.Equal(1, only.Position);
    }

    [Fact]
    public void ConversionBelongsToTheSuccessfulCurrentRead()
    {
        var integer = model.Type("Int32");
        var wide = model.Type("Int64");
        var item = new ElementReadExpression(Node(), integer);
        var conversion = new ImplicitConversionExpression(Node(), item, wide, []);
        var sequence = new ConstructedType(model.Type("Array<,>"), [integer, new UnknownValueType(integer)]);
        var each = new ForEachStatement(new LocalVariable("item", wide), Literal(sequence), Block(), conversion);

        var round = Content(each).Round;

        var current = Assert.Single(round, action => action.Binding is not null);
        Assert.Equal(RoundPhase.Current, current.Phase);
        Assert.Same(conversion, current.Binding!.Conversion);
        Assert.Same(each.Variable, current.Binding.Destination.Root.Binding);
    }
}