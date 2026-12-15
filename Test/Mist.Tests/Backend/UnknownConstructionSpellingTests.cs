using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class UnknownConstructionSpellingTests
{
    [Fact]
    public void AnIntrinsicListClosedWithUnknownIsDynamic()
    {
        Assert.Equal("dynamic", TypeNameEmitter.Emit(ListOf(UnknownType.Instance)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ATwoArgumentIntrinsicWithEitherArgumentUnknownIsDynamic(bool unknownFirst)
    {
        var dictionary = Intrinsic("Dictionary<,>");
        var integer = new HandBuiltModel().Type("Int32");
        IMistType[] arguments = unknownFirst ? [UnknownType.Instance, integer] : [integer, UnknownType.Instance];

        Assert.Equal("dynamic", TypeNameEmitter.Emit(new ConstructedType(dictionary, arguments)));
    }

    [Fact]
    public void AnIntrinsicListContainingAListClosedWithUnknownIsDynamic()
    {
        Assert.Equal("dynamic", TypeNameEmitter.Emit(ListOf(ListOf(UnknownType.Instance))));
    }

    [Fact]
    public void ANonIntrinsicConstructionClosedWithUnknownIsDynamic()
    {
        var box = HandBuiltModel.Class("Box<>");

        Assert.Equal("dynamic", TypeNameEmitter.Emit(new ConstructedType(box, [UnknownType.Instance])));
    }

    [Fact]
    public void AnAbstractClosedWithUnknownKeepsItsInterfaceName()
    {
        var contract = new AbstractType("IBox<>", "Probe", new Scope(null), null, null);
        var closing = new ConstructedType(contract, [UnknownType.Instance]);

        Assert.Equal("Probe.IBox<object>", TypeNameEmitter.Emit(closing));
    }

    [Theory]
    [InlineData(1, "Probe.IBox<object, Const_1>")]
    [InlineData(2, "Probe.IBox<object, Const_2>")]
    public void AnAbstractClosedWithUnknownRetainsItsDependentCarrier(int value, string expected)
    {
        var slots = new HandBuiltSlots();
        var contract = new AbstractType("IBox<,>", "Probe", new Scope(null), null, null);
        contract.TypeParametersList.Add(new TypeParameter("A", 0, contract.Scope, contract));
        contract.TypeParametersList.Add(new TypeParameter("N", 1, contract.Scope, contract) { IsDependent = true, Domain = (MistType)slots.Int });
        var closing = new ConstructedType(contract, [UnknownType.Instance, slots.Literal(value)]);

        Assert.Equal(expected, TypeNameEmitter.Emit(closing));
    }

    [Fact]
    public void AnAbstractKeepsTheIdentityOfANestedUnknownArgument()
    {
        var contract = new AbstractType("IBox<>", "Probe", new Scope(null), null, null);
        var argument = ListOf(UnknownType.Instance);
        var closing = new ConstructedType(contract, [argument]);

        Assert.Equal("Probe.IBox<System.Collections.Generic.List<object>>", TypeNameEmitter.Emit(closing));
        Assert.Equal("dynamic", TypeNameEmitter.Emit(argument));
    }

    [Fact]
    public void AnIntrinsicListWithoutUnknownKeepsItsClrSpelling()
    {
        var integer = new HandBuiltModel().Type("Int32");

        Assert.Equal("System.Collections.Generic.List<int>", TypeNameEmitter.Emit(ListOf(integer)));
    }

    [Fact]
    public void ABareUnknownIsObject()
    {
        Assert.Equal("object", TypeNameEmitter.Emit(UnknownType.Instance));
    }

    private static ConstructedType ListOf(IMistType element)
    {
        return new ConstructedType(Intrinsic("List<>"), [element]);
    }

    private static ClassType Intrinsic(string name)
    {
        return new ClassType(name, "Standard", new Scope(null), null, null)
        {
            Modifiers = new() { IsIntrinsic = true },
        };
    }
}