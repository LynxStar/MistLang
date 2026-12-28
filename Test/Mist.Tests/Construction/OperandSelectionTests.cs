using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Construction;

[Trait("Tier", "1")]
public sealed class OperandSelectionTests
{
    [Fact]
    public void SelectionKeepsResultOrderAndStopsAtTheOperator()
    {
        var box = Class("Box");
        var source = Class("Source");
        var optional = new UnionType([box, Struct("Void")]);
        var first = new LocalReferenceExpression(Node(), new LocalVariable("first", optional));
        var second = new LocalReferenceExpression(Node(), new LocalVariable("second", box));
        var fallback = new CoalesceExpression(Node(), first, new CastExpression(Node(), second, box, [], box), box);
        var convert = Conversion(source, source, box);
        var call = new ImplicitConversionExpression(Node(), Literal(source), box, [new ConversionFunction(convert, source, box)]);
        var flag = Struct("Boolean");
        var choice = new SwitchExpression(Node(), Literal(flag), [
            new SwitchArm(Node(), new CatchAllPattern(Node(), flag, null), Literal(flag), fallback),
            new SwitchArm(Node(), new CatchAllPattern(Node(), flag, null), null, call),
        ], box);

        Assert.Equal([first, second, call], Operands.Selected(choice));
    }

    [Fact]
    public void EachConversionRetainsItsOwnOperandAndCallBoundary()
    {
        var source = Class("Source");
        var parent = Class("Parent");
        var child = Class("Child", parent);
        var input = Literal(source);
        var convert = Conversion(source, source, child, isImplicit: false);
        var call = new CastExpression(Node(), input, parent, [new ConversionFunction(convert, source, child)], child);
        var widened = new ImplicitConversionExpression(Node(), call, parent, []);
        var view = new AsExpression(Node(), widened, child, AsConversionKind.Narrowing, null, new UnionType([child, Struct("Void")]));

        var outer = Operands.Conversion(view)!.Value;
        Assert.True(outer.CanNarrow);
        Assert.Same(widened, outer.Operand);
        var middle = Operands.Conversion(outer.Operand)!.Value;
        Assert.False(middle.CanNarrow);
        Assert.Null(middle.Operator);
        Assert.Same(call, middle.Operand);
        var inner = Operands.Conversion(middle.Operand)!.Value;
        Assert.False(inner.CanNarrow);
        Assert.Same(convert, inner.Operator);
        Assert.Same(input, inner.Operand);
        Assert.Same(child, inner.Site.Type);
    }
}