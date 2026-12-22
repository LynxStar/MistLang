using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class SwitchArgumentPinningDecisionTests
{
    private readonly HandBuiltModel model = new();

    [Theory]
    [InlineData("Int64", "long")]
    [InlineData("Byte", "byte")]
    [InlineData("Double", "double")]
    [InlineData("Int32", null)]
    public void ASwitchOfConstantsNamesTheSelectedSlotUnlessItAlreadyHasThatType(string slot, string? expected)
    {
        var parameter = new Parameter("a", model.Type(slot));

        Assert.Equal(expected, OverloadPinning.CastForSwitch(Switches.Of(model, 5L, 6L), parameter, parameter.Type, Method(parameter)));
    }

    [Fact]
    public void AnExactSlotIsNamedWhereAnotherArgumentCanTieTheOverloads()
    {
        var parameter = new Parameter("a", model.Type("Int32"));
        var selected = Method(parameter, new Parameter("b", model.Type("Int32")));
        var choice = Switches.Of(model, 5L, 6L);

        Assert.Null(OverloadPinning.CastForSwitch(choice, parameter, parameter.Type, selected));
        selected.DeclaringType!.MethodsList.Add(Method(new Parameter("a", model.Type("Byte")), new Parameter("b", model.Type("Byte"))));
        Assert.Equal("int", OverloadPinning.CastForSwitch(choice, parameter, parameter.Type, selected));
    }

    [Fact]
    public void ACopyThatIsEmittedAsTheSwitchItselfIsNamedToo()
    {
        var integer = new ClassType("Int32", "System", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsIntrinsic = true } };
        var copy = new Method("Clone", integer, [], new MemberModifiers { IsIntrinsic = true }) { DeclaringType = integer };
        var access = new MemberAccessExpression(HandBuiltModel.Node(), Switches.Of(model, 5L, 6L), "Clone", integer);
        var parameter = new Parameter("a", model.Type("Int64"));

        Assert.Equal("long", OverloadPinning.CastForSwitch(new InvocationExpression(HandBuiltModel.Node(), access, [], integer, copy, []),
            parameter, parameter.Type, Method(parameter)));
    }

    [Fact]
    public void ALocalAndADefaultValueStayBare()
    {
        var integer = model.Type("Int32");
        var parameter = new Parameter("a", model.Type("Int64"));
        var local = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("i", integer));

        Assert.Null(OverloadPinning.CastForArgument(local, parameter, parameter.Type, Method(parameter)));
        Assert.Null(OverloadPinning.CastForArgument(new DefaultExpression(HandBuiltModel.Node(), integer), parameter, parameter.Type, Method(parameter)));
    }

    [Fact]
    public void ASlotStillOpenInTheCalleeIsNotNamed()
    {
        var owner = HandBuiltModel.Class("Calls");
        var open = new TypeParameter("T", 0, owner.Scope, owner);
        var parameter = new Parameter("a", open);

        Assert.Null(OverloadPinning.CastForSwitch(Switches.Of(model, 5L, 6L), parameter, open, Method(parameter)));
    }

    [Fact]
    public void ASwitchInsideATupleLiteralNamesTheWholeSelectedTuple()
    {
        var integer = model.Type("Int32");
        var wide = model.Type("Int64");
        var tuple = new TupleLiteralExpression(HandBuiltModel.Node(), [HandBuiltModel.Literal(integer, 5L), Switches.Of(model, 5L, 6L)],
            [null, null], new TupleType([integer, integer]));
        var target = new TupleType([wide, wide]);

        Assert.Equal("(long, long)", OverloadPinning.CastForArgument(tuple, target, target, overloaded: true));
    }

    private static Method Method(params Parameter[] parameters)
    {
        var owner = HandBuiltModel.Class("Calls");
        var method = new Method("Take", owner, [.. parameters], new MemberModifiers { IsStatic = true }) { DeclaringType = owner };
        owner.MethodsList.Add(method);
        return method;
    }
}

[Trait("Tier", "2")]
public sealed class SwitchArgumentEmissionTests
{
    private const string Pinned = "((long)(i switch { 5 => 5, var _ => 6 }))";

    private readonly HandBuiltModel model = new();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACallNamesTheSelectedSlotForMistAndClrMembersAlike(bool projected)
    {
        var owner = HandBuiltModel.Class("Calls");
        var wide = model.Type("Int64");
        var selected = new Method("Take", owner, [new Parameter("a", wide)], new MemberModifiers { IsStatic = true, IsClrProjected = projected })
        { DeclaringType = owner };
        owner.MethodsList.Add(selected);
        var call = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), selected),
            [Switches.Of(model, 5L, 6L)], selected.ReturnType, selected, [wide]);

        Assert.Equal($"Take({Pinned})", Emit(call));
    }

    [Fact]
    public void AConstructionNamesTheSelectedSlot()
    {
        var owner = HandBuiltModel.Class("Num");
        var wide = model.Type("Int64");
        var selected = new Constructor("Num", owner, [new Parameter("a", wide)], new MemberModifiers()) { DeclaringType = owner };
        owner.ConstructorsList.Add(selected);

        Assert.Equal($"new Num({Pinned})", Emit(new NewExpression(HandBuiltModel.Node(), owner, [Switches.Of(model, 5L, 6L)], selected, [], [wide])));
    }

    [Fact]
    public void AnIndexNamesTheSelectedSlot()
    {
        var owner = HandBuiltModel.Class("Bag");
        var wide = model.Type("Int64");
        var selected = new Indexer(wide, [new Parameter("k", wide)], new MemberModifiers()) { DeclaringType = owner };
        owner.IndexersList.Add(selected);
        var index = new IndexExpression(HandBuiltModel.Node(), new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("bag", owner)),
            Switches.Of(model, 5L, 6L), wide)
        { Indexer = selected, ParameterType = wide };

        Assert.Equal($"bag[{Pinned}]", Emit(index));
    }

    private static string Emit(Expression expression)
    {
        return BodyEmitter.Render(expression, new DiagnosticBag());
    }
}

file static class Switches
{
    public static SwitchExpression Of(HandBuiltModel model, long first, long second)
    {
        var node = HandBuiltModel.Node();
        IMistType integer = model.Type("Int32");
        return new SwitchExpression(node, new LocalReferenceExpression(node, new LocalVariable("i", integer)),
        [
            new SwitchArm(node, new ComparisonPattern(node, integer, ComparisonKind.Equal, HandBuiltModel.Literal(integer, 5L)), null, HandBuiltModel.Literal(integer, first)),
            new SwitchArm(node, new CatchAllPattern(node, integer, null), null, HandBuiltModel.Literal(integer, second)),
        ], integer);
    }
}