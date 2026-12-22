using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.CloneFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class CallableGetterDecisionTests
{
    private readonly CloneFragments f = new();

    [Theory]
    [InlineData(ValueShape.Function, true)]
    [InlineData(ValueShape.TypeParameter, true)]
    [InlineData(ValueShape.OptionalFunction, true)]
    [InlineData(ValueShape.TupleEndingInFunction, true)]
    [InlineData(ValueShape.NamedTupleWithFunction, true)]
    [InlineData(ValueShape.NestedTupleWithFunction, true)]
    [InlineData(ValueShape.TupleWithOptionalFunction, true)]
    [InlineData(ValueShape.OptionalTupleWithFunction, true)]
    [InlineData(ValueShape.Number, false)]
    [InlineData(ValueShape.OptionalNumber, false)]
    [InlineData(ValueShape.NestedTupleOfNumbers, false)]
    public void AValueCarriesACallableThroughOptionalsAndTuples(ValueShape shape, bool carries)
    {
        Assert.Equal(carries, CallableGetter.CanCarry(TypeOf(shape)));
    }

    [Theory]
    [InlineData(ReadForm.OwnProperty)]
    [InlineData(ReadForm.ReceiverProperty)]
    [InlineData(ReadForm.ExtensionProperty)]
    [InlineData(ReadForm.Indexer)]
    public void AReadSelectsItsGetterByTheTypeItYields(ReadForm form)
    {
        var owner = Class("Holder");
        var element = new TypeParameter("T", 0, owner.Scope, owner);
        var scope = new MemberScope(owner.Scope);
        var getter = new PropertyAccessor();
        var property = new Property("Item", element, Public) { DeclaringType = owner, Scope = scope, Getter = getter };
        var indexer = new Indexer(element, [new Parameter("index", f.Int)], Public) { DeclaringType = owner, Scope = scope, Getter = getter };
        var receiver = Ref(new LocalVariable("holder", owner));

        var selected = CallableGetter.Of(read(new FunctionType([], f.Int)));

        Assert.NotNull(selected);
        Assert.Same(form == ReadForm.Indexer ? indexer : property, selected.Member);
        Assert.Same(scope, selected.Scope);
        Assert.Same(getter, selected.Getter);
        Assert.Null(CallableGetter.Of(read(f.Int)));

        Expression read(IMistType type)
        {
            return form switch
            {
                ReadForm.OwnProperty => new PropertyReferenceExpression(HandBuiltModel.Node(), property, type),
                ReadForm.ReceiverProperty => new MemberAccessExpression(HandBuiltModel.Node(), receiver, "Item", type,
                    member: new PropertyResult(property, owner, [])),
                ReadForm.ExtensionProperty => new ExtensionPropertyAccessExpression(HandBuiltModel.Node(), receiver, property, "Extensions", type),
                _ => new IndexExpression(HandBuiltModel.Node(), receiver, HandBuiltModel.Literal(f.Int, 0), type) { Indexer = indexer },
            };
        }
    }

    [Fact]
    public void AReadWithoutADeclaredGetterSelectsNone()
    {
        var callable = new FunctionType([], f.Int);
        var tuple = new TupleType([callable]);
        var field = new MemberAccessExpression(HandBuiltModel.Node(), Ref(new LocalVariable("pair", tuple)), "Item1", callable,
            member: new FieldResult(tuple.PositionalFields[0], tuple, []));
        var element = new IndexExpression(HandBuiltModel.Node(), Ref(new LocalVariable("items", f.Probe)), HandBuiltModel.Literal(f.Int, 0), callable);

        Assert.Null(CallableGetter.Of(field));
        Assert.Null(CallableGetter.Of(element));
        Assert.Null(CallableGetter.Of(Ref(new LocalVariable("action", callable))));
        Assert.Null(CallableGetter.Of(new Property("Unscoped", callable, Public) { DeclaringType = f.Probe, Getter = new PropertyAccessor() }));
    }

    [Theory]
    [InlineData(TargetOwner.MistClass, true)]
    [InlineData(TargetOwner.MistClassOverMistBase, true)]
    [InlineData(TargetOwner.Struct, true)]
    [InlineData(TargetOwner.AbstractType, false)]
    [InlineData(TargetOwner.ClrClass, false)]
    [InlineData(TargetOwner.MistClassOverClrBase, false)]
    [InlineData(TargetOwner.MistClassOverUnresolvedBase, false)]
    [InlineData(TargetOwner.SealedClassOverClrBase, true)]
    public void OnlyAnOwnerThatCannotDispatchVirtuallyFixesAnInstanceGetter(TargetOwner owner, bool isFixed)
    {
        AssertFixed(OwnerOf(owner), Public, isFixed);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void AStaticOrSealedGetterIsFixedWhereItsOwnerIsNot(bool isStatic, bool isSealed)
    {
        AssertFixed(OwnerOf(TargetOwner.MistClassOverClrBase), Public with { IsStatic = isStatic, IsSealed = isSealed }, isFixed: true);
    }

    [Fact]
    public void AnExtensionGetterIsFixedWithoutADeclaringType()
    {
        var block = new ExtensionBlock("self", "Probe", new ExtensionScope(f.Probe.Scope), null);
        var extension = new Property("Item", f.Int, Public) { DeclaringBlock = block, Scope = new MemberScope(block.Scope) };
        var ownerless = new Property("Item", f.Int, Public) { Scope = new MemberScope(block.Scope) };

        Assert.True(CallableGetter.Of(extension)!.Fixed);
        Assert.False(CallableGetter.Of(ownerless)!.Fixed);
    }

    private void AssertFixed(MemberType owner, MemberModifiers modifiers, bool isFixed)
    {
        var property = new Property("Item", f.Int, modifiers) { DeclaringType = owner, Scope = new MemberScope(owner.Scope) };
        var indexer = new Indexer(f.Int, [new Parameter("index", f.Int)], modifiers) { DeclaringType = owner, Scope = new MemberScope(owner.Scope) };

        Assert.Equal(isFixed, CallableGetter.Of(property)!.Fixed);
        Assert.Equal(isFixed, CallableGetter.Of(indexer)!.Fixed);
    }

    private static MemberType OwnerOf(TargetOwner owner)
    {
        var clr = new ClassType("Base", "Clr", new Scope(null), null, null) { Assembly = MistAssembly.Ambient };
        var type = Class("Holder");
        switch(owner)
        {
            case TargetOwner.Struct:
                return HandBuiltModel.Struct("Holder");
            case TargetOwner.AbstractType:
                return new AbstractType("IHolder", "Probe", new Scope(null), null, null);
            case TargetOwner.ClrClass:
                return clr;
            case TargetOwner.MistClassOverMistBase:
                type.BaseType = Class("Base");
                break;
            case TargetOwner.MistClassOverClrBase:
                type.BaseType = clr;
                break;
            case TargetOwner.MistClassOverUnresolvedBase:
                type.BaseUnresolved = true;
                break;
            case TargetOwner.SealedClassOverClrBase:
                type.BaseType = clr;
                type.Modifiers = type.Modifiers with { IsSealed = true };
                break;
        }

        return type;
    }

    private IMistType TypeOf(ValueShape shape)
    {
        var callable = new FunctionType([], f.Int);
        return shape switch
        {
            ValueShape.Function => callable,
            ValueShape.TypeParameter => new TypeParameter("T", 0, f.Probe.Scope, f.Probe),
            ValueShape.OptionalFunction => Optional(callable),
            ValueShape.TupleEndingInFunction => new TupleType([f.Int, callable]),
            ValueShape.NamedTupleWithFunction => new NamedTupleType(new TupleType([f.Int, callable]), ["count", "action"]),
            ValueShape.NestedTupleWithFunction => new TupleType([f.Int, new TupleType([f.Int, callable])]),
            ValueShape.TupleWithOptionalFunction => new TupleType([f.Int, Optional(callable)]),
            ValueShape.OptionalTupleWithFunction => Optional(new TupleType([f.Int, callable])),
            ValueShape.OptionalNumber => Optional(f.Int),
            ValueShape.NestedTupleOfNumbers => new TupleType([f.Int, new TupleType([f.Int, f.Int])]),
            _ => f.Int,
        };
    }

    private IMistType Optional(IMistType type)
    {
        return f.Model.Interner.GetOrCreateUnionType([type, new StructType("Void", "Standard", null, null, null)]);
    }

    public enum ValueShape
    {
        Function,
        TypeParameter,
        OptionalFunction,
        TupleEndingInFunction,
        NamedTupleWithFunction,
        NestedTupleWithFunction,
        TupleWithOptionalFunction,
        OptionalTupleWithFunction,
        Number,
        OptionalNumber,
        NestedTupleOfNumbers,
    }

    public enum ReadForm
    {
        OwnProperty,
        ReceiverProperty,
        ExtensionProperty,
        Indexer,
    }

    public enum TargetOwner
    {
        MistClass,
        MistClassOverMistBase,
        Struct,
        AbstractType,
        ClrClass,
        MistClassOverClrBase,
        MistClassOverUnresolvedBase,
        SealedClassOverClrBase,
    }

    [Theory]
    [InlineData(CarrierShape.Function, true)]
    [InlineData(CarrierShape.OptionalFunction, true)]
    [InlineData(CarrierShape.FunctionOrNumber, true)]
    [InlineData(CarrierShape.FunctionOrNumberOrVoid, true)]
    [InlineData(CarrierShape.TupleOfFunctionOrNumber, true)]
    [InlineData(CarrierShape.Number, false)]
    [InlineData(CarrierShape.OptionalNumber, false)]
    [InlineData(CarrierShape.NumberOrTupleOfNumbers, false)]
    public void AReadCarriesACallableWhenAnyConstituentCan(CarrierShape shape, bool carries)
    {
        var function = new FunctionType([], f.Int);
        var nothing = new StructType("Void", "Standard", null, null, null);
        var type = shape switch
        {
            CarrierShape.Function => function,
            CarrierShape.OptionalFunction => Union(function, nothing),
            CarrierShape.FunctionOrNumber => Union(function, f.Int),
            CarrierShape.FunctionOrNumberOrVoid => Union(function, f.Int, nothing),
            CarrierShape.TupleOfFunctionOrNumber => new TupleType([f.Int, Union(function, f.Int)]),
            CarrierShape.OptionalNumber => Union(f.Int, nothing),
            CarrierShape.NumberOrTupleOfNumbers => Union(f.Int, new TupleType([f.Int, f.Int])),
            _ => f.Int,
        };

        Assert.Equal(carries, CallableGetter.CanCarry(type));
    }

    private IMistType Union(params IMistType[] constituents)
    {
        return f.Model.Interner.GetOrCreateUnionType(constituents);
    }

    public enum CarrierShape
    {
        Function,
        OptionalFunction,
        FunctionOrNumber,
        FunctionOrNumberOrVoid,
        TupleOfFunctionOrNumber,
        Number,
        OptionalNumber,
        NumberOrTupleOfNumbers,
    }
}