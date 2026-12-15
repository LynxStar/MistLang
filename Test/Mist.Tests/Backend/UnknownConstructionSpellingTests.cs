using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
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

    [Theory]
    [InlineData(true, "System.Collections.Generic.List<object>")]
    [InlineData(false, "dynamic")]
    public void AClosedAbstractSignaturePreservesTheOpenSignatureRepresentation(bool closesParameter, string expected)
    {
        var parameter = new TypeParameter("A", 0, new Scope(null), null);
        using var substitution = TypeNameEmitter.Substituting(TypeSubstitution.Empty.With(parameter, UnknownType.Instance), abstractSignature: true);

        Assert.Equal(expected, TypeNameEmitter.Emit(ListOf(closesParameter ? parameter : UnknownType.Instance)));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AStructuralTypeSpellsEachComponentFromTheOpenSignature(bool function, bool explicitView)
    {
        var unknown = UnknownType.Instance;
        var parameter = new TypeParameter("A", 0, new Scope(null), null);
        var sibling = explicitView ? ListOf(unknown) : (IMistType)unknown;
        var siblingName = explicitView ? "dynamic" : "object";
        var type = function ? (IMistType)new FunctionType([sibling], parameter) : new TupleType([parameter, sibling]);
        const string nominal = "System.Collections.Generic.List<object>";
        using var substitution = TypeNameEmitter.Substituting(TypeSubstitution.Empty.With(parameter, ListOf(unknown)), abstractSignature: true);

        Assert.Equal(function ? $"System.Func<{siblingName}, {nominal}>" : $"({nominal}, {siblingName})", TypeNameEmitter.Emit(type));
    }

    [Fact]
    public void AConstraintNamesTheConstructionWithItsUnknownArgument()
    {
        var scope = new Scope(null);
        var argument = new TypeParameter("A", 0, scope, null);
        var constrained = new TypeParameter("T", 0, scope, null);
        constrained.ConstraintsList.Add(new TypeConstraint(argument));
        using var substitution = TypeNameEmitter.Substituting(TypeSubstitution.Empty.With(argument, ListOf(UnknownType.Instance)));

        Assert.Equal(["System.Collections.Generic.List<object>"], ConstraintEmitter.Parts(constrained, liftSlots: true));
    }

    [Theory]
    [InlineData(true, "<System.Collections.Generic.List<object>>")]
    [InlineData(false, "<dynamic>")]
    public void AMethodTypeArgumentUsesTheNominalTypeWhenConstrainedByTheAbstract(bool isConstrained, string expected)
    {
        var contract = new AbstractType("IBuffer<>", "Probe", new Scope(null), null, null);
        var element = new TypeParameter("A", 0, contract.Scope, contract);
        contract.TypeParametersList.Add(element);
        var method = new Method("Use", UnknownType.Instance, [], default) { DeclaringType = contract };
        var parameter = new TypeParameter("T", 0, contract.Scope, contract) { DeclaringMethod = method };
        method.TypeParametersList.Add(parameter);
        if(isConstrained)
        {
            parameter.ConstraintsList.Add(new TypeConstraint(element));
        }

        Assert.Equal(expected, BodyEmitter.EmitTypeArguments([ListOf(UnknownType.Instance)], method.TypeParametersList));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnErasedAnswerNeedsABridgeOnlyWhenTheInterfaceExpectsANominalType(bool closesParameter)
    {
        var contract = new AbstractType("IBuffer<>", "Probe", new Scope(null), null, null);
        var element = new TypeParameter("A", 0, contract.Scope, contract);
        contract.TypeParametersList.Add(element);
        var view = ListOf(UnknownType.Instance);
        var slotType = closesParameter ? ListOf(element) : view;
        var slot = new Method("Read", UnknownType.Instance, [new Parameter("items", slotType)], default) { DeclaringType = contract };
        var answer = new Method("Read", UnknownType.Instance, [new Parameter("items", view)], default);
        var closing = TypeSubstitution.Empty.With(element, UnknownType.Instance);

        Assert.Equal(closesParameter, ConstraintSlotBridgeEmitter.Bridges(slot, answer, closing, TypeSubstitution.Empty));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AQualifiedReturnUsesTheSlotSignatureWhenTheInterfaceExpectsANominalType(bool closesParameter)
    {
        var contract = new AbstractType("IBuffer<>", "Probe", new Scope(null), null, null);
        var element = new TypeParameter("A", 0, contract.Scope, contract);
        contract.TypeParametersList.Add(element);
        var view = ListOf(UnknownType.Instance);
        var slot = new Method("Read", closesParameter ? ListOf(element) : view, [], default) { DeclaringType = contract };
        contract.MethodsList.Add(slot);
        var closing = new ConstructedType(contract, [UnknownType.Instance]);
        var answer = new Method("Read", view, [], default) { ImplementedClosing = closing };

        Assert.Same(closesParameter ? slot : answer, MethodEmitter.Contract(answer, closing).Slot);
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