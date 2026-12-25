using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class ClrCatchArgumentPreparationTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public void ForwardedPackPreparesItsOperandOnceWithTheClosedTupleWidth(int width)
    {
        var number = Struct("Number");
        var text = Class("Text");
        var flag = Struct("Flag");
        IMistType[] elements = [number, text, flag];
        var closedElements = elements.Take(width).ToArray();
        var pack = new TypeParameter("TArgs", 0, new Scope(null), null) { PackKind = TypePackKind.Unbracketed };
        var spreadType = new SpreadType(pack);
        var openTuple = new TupleType([spreadType]);
        var operation = Local("operation", new FunctionType([spreadType], number));
        var operand = Local("args", openTuple);
        var spread = new SpreadExpression(Node(), operand, openTuple);
        var closing = new LiftedType(Class("Type"), new TypePackValue(closedElements));
        var call = Call(operation, spread);

        // A proven pack forward survives binding; its width is supplied by the enclosing closing.
        using(TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([pack], [closing])))
        {
            var prepared = ClrCatchArguments.Prepare(call);

            Assert.Collection(prepared,
                input => AssertOrdinary(input, operation),
                input =>
                {
                    Assert.Same(operand, input.Value);
                    Assert.Equal(closedElements, Assert.IsAssignableFrom<ITupleType>(input.Type).ElementTypes);
                    Assert.Equal(width, input.Width);
                    Assert.True(input.Spread);
                });
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public void ForwardedPackPreparesItsOperandOnceWithTheMonomorphizedWidth(int width)
    {
        var number = Struct("Number");
        var pack = new TypeParameter("TArgs", 0, new Scope(null), null) { PackKind = TypePackKind.Unbracketed };
        var spreadType = new SpreadType(pack);
        var tuple = new TupleType([spreadType]);
        var operation = Local("operation", new FunctionType([spreadType], number));
        var operand = Local("args", tuple);
        var call = Call(operation, new SpreadExpression(Node(), operand, tuple));

        using var monomorph = Monomorph.For([pack], [width])!.Enter();
        var prepared = ClrCatchArguments.Prepare(call);

        Assert.Collection(prepared,
            input => AssertOrdinary(input, operation),
            input =>
            {
                Assert.Same(operand, input.Value);
                Assert.Same(tuple, input.Type);
                Assert.Equal(width, input.Width);
                Assert.True(input.Spread);
            });
    }

    [Fact]
    public void AdjacentProjectionsOfDifferentReceiversRemainSeparateAndInOrder()
    {
        var number = Struct("Number");
        var text = Class("Text");
        var tuple = new TupleType([number, text]);
        var operation = Local("operation", new FunctionType([text, number, text, number], number));
        var before = Local("before", text);
        var left = new MemberAccessExpression(Node(), Local("left", tuple), "Item1", number);
        var right = new MemberAccessExpression(Node(), Local("right", tuple), "Item2", text);
        var after = Local("after", number);

        var prepared = ClrCatchArguments.Prepare(Call(operation, before, left, right, after));

        Assert.Collection(prepared,
            input => AssertOrdinary(input, operation),
            input => AssertOrdinary(input, before),
            input => AssertOrdinary(input, left),
            input => AssertOrdinary(input, right),
            input => AssertOrdinary(input, after));
    }

    [Fact]
    public void AnExpandedSpreadPreparesTheOperandItsSourceEvaluatesOnce()
    {
        var number = Struct("Number");
        var text = Class("Text");
        var tuple = new TupleType([number, text]);
        var operation = Local("operation", new FunctionType([number, text], number));
        var operand = new MemberAccessExpression(Node(), Local("holder", text), "Pair", tuple);
        var source = new SpreadSourceExpression(Node(), operand);

        var prepared = ClrCatchArguments.Prepare(Call(
            operation,
            new MemberAccessExpression(Node(), source, "Item1", number),
            new MemberAccessExpression(Node(), new SpreadSourceReadExpression(Node(), source), "Item2", text)));

        Assert.Collection(prepared,
            input => AssertOrdinary(input, operation),
            input =>
            {
                Assert.Same(operand, input.Value);
                Assert.Same(tuple, input.Type);
                Assert.Equal(2, input.Width);
                Assert.True(input.Spread);
            });
    }

    private static void AssertOrdinary(ClrCatchArguments.Prepared prepared, Expression value)
    {
        Assert.Same(value, prepared.Value);
        Assert.Same(value.Type, prepared.Type);
        Assert.Equal(1, prepared.Width);
        Assert.False(prepared.Spread);
    }

    private static LocalReferenceExpression Local(string name, IMistType type)
    {
        return new LocalReferenceExpression(Node(), new LocalVariable(name, type));
    }

    private static InvocationExpression Call(params Expression[] arguments)
    {
        var result = Class("Result");
        var method = new Method("Catch", result, [], new MemberModifiers { IsStatic = true });
        return new InvocationExpression(Node(), new MethodReferenceExpression(Node(), method), arguments, result, method, null);
    }
}