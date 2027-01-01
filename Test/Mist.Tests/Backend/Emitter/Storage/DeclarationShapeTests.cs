using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Storage;
using Mist.Backends.CSharpTranspiler.Emitter.Waits;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend.Emitter.Storage;

[Trait("Tier", "2")]
public sealed class DeclarationShapeTests
{
    [Fact]
    public void APrivateNestedDeclarationBelongsToItsClosedOwner()
    {
        var outer = HandBuiltModel.Class("Outer");
        var nested = new ClassType("Secret", "Probe", null, outer, null)
        {
            Modifiers = new MemberModifiers { Accessibility = Accessibility.Private },
        };

        var result = Choose(Type(nested), Type(outer));

        var name = Assert.IsType<CsNamed>(result.Types[nested]);
        Assert.Equal(result.Types[outer], name.Parent);
        Assert.Equal("Secret", name.Name);
        Assert.Equal(Accessibility.Private, result.Layouts[nested].Access);
    }

    [Fact]
    public void ProtectedStructMembersAndRestrictedSignaturesStayAssemblyLocal()
    {
        var type = HandBuiltModel.Struct("Token");
        var hidden = HandBuiltModel.Class("Hidden");
        hidden.Modifiers = new MemberModifiers { Accessibility = Accessibility.Internal };
        var guard = new MemberModifiers { Accessibility = Accessibility.Protected };
        var field = new Field("Next", type, default, guard) { DeclaringType = type };
        var read = Member(type, new Method("Read", type, [], guard) { DeclaringType = type });
        var leak = Member(type, new Method("Other", hidden, [], default) { DeclaringType = type });

        var result = Choose(Type(type, [new ClosedField(field, type, null)], [read, leak]), Type(hidden));

        Assert.Equal(Accessibility.Internal, result.Layouts[type].Fields[field].Access);
        Assert.Equal(Accessibility.Internal, result.Signatures[read.Signature.Key].Access);
        Assert.Equal(Accessibility.Internal, result.Signatures[leak.Signature.Key].Access);
    }

    [Fact]
    public void ACopiedPropertyKeepsItsPrivateInitializationContractSeparateFromStorage()
    {
        var type = HandBuiltModel.Class("Receipt");
        type.CloneSource = HandBuiltModel.Class("Bill");
        var property = new Property("Cost", type, default)
        {
            DeclaringType = type,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true, IsInit = true, Accessibility = Accessibility.Private },
        };
        type.PropertiesList.Add(property);
        var field = new Field("Cost", type, default, default) { DeclaringType = type };
        var getter = new MemberBody(property, "Cost", type, default) { DeclaringType = type };
        var closed = Type(type, [new ClosedField(field, type, null)]);
        closed = closed with { Table = closed.Table with { Methods = [new MethodKey(getter, type, [])] } };

        var layout = Choose(closed).Layouts[type];

        var shape = Assert.IsType<AccessorLayout>(layout.Stored(field));
        Assert.True(shape.Automatic);
        Assert.True(shape.Init);
        Assert.Equal(Accessibility.Private, shape.Set);
        Assert.NotEqual(shape.Name, shape.Storage);
    }

    [Fact]
    public void AnIndexerKeepsBracketAccessWhenItsMetadataNameIsTaken()
    {
        var type = HandBuiltModel.Class("Map");
        var field = new Field("Item", type, default, default) { DeclaringType = type };
        var index = new Indexer(type, [new Parameter("key", type)], default) { DeclaringType = type, Getter = new PropertyAccessor() };
        var getter = new MemberBody(index, "GetItem", type, default, index.ParametersList) { DeclaringType = type };

        var result = Choose(Type(type, [new ClosedField(field, type, null)], [Member(type, getter)]));

        var shape = result.Layouts[type].Accessors[index];
        Assert.True(shape.Indexed);
        Assert.NotNull(shape.IndexerName);
        Assert.NotEqual("Item", shape.IndexerName);
    }

    [Fact]
    public void AnAbstractPropertyHasOneImplementationForBothAccessors()
    {
        var contract = new AbstractType("Reading", "Probe", null, null, null);
        var owner = HandBuiltModel.Class("Meter");
        var property = new Property("Value", owner, default)
        {
            DeclaringType = contract,
            Getter = new PropertyAccessor(),
            Setter = new PropertyAccessor(),
        };
        var read = Member(contract, MemberBody.Getter(property, contract).Declaration).Signature;
        var write = Member(contract, MemberBody.Setter(property, contract, owner).Declaration).Signature;
        var slots = Type(contract) with { Signatures = [new SignatureOnly(read, null), new SignatureOnly(write, null)] };
        var get = Member(owner, new Method("Read", owner, [], default) { DeclaringType = owner });
        var set = Member(owner, new Method("Write", owner, [new Parameter("value", owner)], default) { DeclaringType = owner });
        var type = Type(owner, members: [get, set]);
        type = type with
        {
            Table = type.Table with { Bindings = [new SlotBinding(read.Key, get.Signature.Key), new SlotBinding(write.Key, set.Signature.Key)] },
        };

        var result = Choose(slots, type);

        var bridge = Assert.Single(result.Layouts[owner].Forwarders);
        Assert.Equal(result.Signatures[get.Signature.Key], bridge.Target);
        Assert.Equal(result.Signatures[set.Signature.Key], bridge.Setter);
    }

    [Fact]
    public void OperatorSignaturesRequireTheClosedOwnerAsAnOperandOrConversionEndpoint()
    {
        var owner = HandBuiltModel.Struct("Distance");
        var other = HandBuiltModel.Struct("Length");
        var add = new Operator(OperatorKind.Plus, owner, [new Parameter("x", owner), new Parameter("y", other)],
            new MemberModifiers { IsStatic = true })
        { DeclaringType = owner };
        var sum = Member(owner, add);
        var cast = Member(owner, HandBuiltModel.Conversion(owner, owner, other, isImplicit: false));

        var result = Choose(Type(owner, members: [sum, cast]), Type(other));

        var operators = result.Layouts[owner].Operators;
        Assert.Equal("+", operators[sum.Signature.Key].Symbol);
        Assert.False(operators[cast.Signature.Key].Implicit);
    }

    [Fact]
    public void APublicExtensionExposesBothItsCarrierAndItsDeclaredName()
    {
        var target = HandBuiltModel.Class("Item");
        var carrier = HandBuiltModel.Class("Extensions");
        carrier.Modifiers = new MemberModifiers { IsStatic = true, Accessibility = Accessibility.Internal };
        var block = new ExtensionBlock("self", "Probe", new Scope(null), null) { Receiver = new LocalVariable("self", target) };
        var method = new Method("Echo", target, [], default) { DeclaringBlock = block };
        var member = Member(carrier, method, [target]);

        var result = Choose(Type(carrier, members: [member]), Type(target));

        Assert.Equal(Accessibility.Public, result.Layouts[carrier].Access);
        var signature = result.Signatures[member.Signature.Key];
        Assert.True(signature.Extension);
        Assert.Equal("Echo", signature.Name);
    }

    [Fact]
    public void AReachedCloneOverridesTheNearestDemandedBaseSlot()
    {
        var parent = HandBuiltModel.OwnedClass("Base");
        var child = HandBuiltModel.OwnedClass("Derived", parent);
        var root = Type(parent, members: [Clone(parent)]);
        var derived = Type(child, members: [Clone(child)]);
        derived = derived with { Table = derived.Table with { Base = root.Table } };

        var result = Choose(derived, root);

        Assert.True(result.Layouts[parent].CloneVirtual);
        Assert.True(result.Layouts[child].CloneOverride);
        Assert.Equal(result.Types[child], result.Signatures[derived.Members[0].Signature.Key].Result);
    }

    [Fact]
    public void OnlyReferenceInputsOfBoundNativeSlotsAreWidened()
    {
        var answer = HandBuiltModel.Class("Answer");
        var text = HandBuiltModel.Class("Text");
        var count = HandBuiltModel.Struct("Count");
        var contract = new AbstractType("IShow", "Probe", null, null, null)
        {
            Assembly = new MistAssembly("Runtime", MistAssemblyKind.Ambient),
        };
        var slot = new Method("Show", text, [new Parameter("first", text) { ClrDeclaresNullable = true },
            new Parameter("second", count) { ClrDeclaresNullable = true }], default)
        { DeclaringType = contract };
        var render = Member(answer, new Method("Render", text, [new Parameter("a", text), new Parameter("b", count)], default) { DeclaringType = answer });
        var ordinary = Member(answer, new Method("Ordinary", text, render.Signature.Key.Declaration.ParametersList, default) { DeclaringType = answer });
        var owner = Type(answer, members: [render, ordinary]);
        var binding = new SlotBinding(MethodKey.Plain(slot), render.Signature.Key);
        owner = owner with { Table = owner.Table with { Bindings = [binding] } };
        var program = new ClosedProgram(null, [owner, Type(text), Type(count)], [answer, text, count], [Member(contract, slot).Signature]);

        var result = Representation.Choose(new AnalyzedProgram(program, [], []));

        var forward = Assert.Single(result.Layouts[answer].Forwarders);
        Assert.Equal(new CsNullable(result.Types[text]), forward.Slot.Parameters[0]);
        Assert.Equal(forward.Slot.Parameters[0], forward.Target.Parameters[0]);
        Assert.Equal(result.Types[count], forward.Target.Parameters[1]);
        Assert.Equal(result.Types[text], result.Signatures[ordinary.Signature.Key].Parameters[0]);
    }

    [Fact]
    public void AReferenceCloneConversionHasANullableSurfaceAndANonnullableCopyBody()
    {
        var owner = HandBuiltModel.Class("Receipt");
        var other = HandBuiltModel.Class("Bill");
        var copy = new CastOperator(other, new Parameter("value", owner), true, new MemberModifiers { IsStatic = true })
        {
            DeclaringType = owner,
            CopiesClone = true,
        };
        var member = Member(owner, copy);

        var result = Choose(Type(owner, members: [member]), Type(other));

        var key = member.Signature.Key;
        var signature = Assert.IsType<CsSignature>(result.Layouts[owner].Operators[key].NullableCopy);
        Assert.Equal(new CsNullable(result.Types[owner]), Assert.Single(signature.Parameters));
        Assert.Equal(new CsNullable(result.Types[other]), signature.Result);
        Assert.Equal(result.Types[other], result.Signatures[key].Result);
    }

    [Fact]
    public void AStoredPublicGetterBindsBothTheDirectReadAndTheInterfaceSlot()
    {
        var contract = new AbstractType("IError", "Probe", null, null, null);
        var owner = HandBuiltModel.Struct("Error");
        var property = new Property("Message", owner, new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor { IsAuto = true },
        };
        owner.PropertiesList.Add(property);
        var slot = new Property("Message", owner, default) { DeclaringType = contract, Getter = new PropertyAccessor() };
        var read = Member(contract, MemberBody.Getter(slot, contract).Declaration).Signature;
        var get = Member(owner, MemberBody.Getter(property, owner).Declaration).Signature;
        var field = new Field("Message", owner, default, property.Modifiers) { DeclaringType = owner };
        var type = Type(owner, [new ClosedField(field, owner, null)]);
        type = type with
        {
            Signatures = [new SignatureOnly(get, null)],
            Table = type.Table with { Bindings = [new SlotBinding(read.Key, get.Key)] },
        };

        var result = Choose(Type(contract) with { Signatures = [new SignatureOnly(read, null)] }, type);

        var layout = result.Layouts[owner];
        Assert.Same(layout.Stored(field), result.Signatures[get.Key].Accessor);
        Assert.Equal("Message", result.Signatures[get.Key].Name);
        Assert.True(Assert.Single(layout.Forwarders).Implicit);
    }

    [Fact]
    public void AClosingKeepsItsNameUnlessTheSameOwnerEmitsACollidingSignature()
    {
        var owner = HandBuiltModel.Class("Box");
        var unrelated = HandBuiltModel.Class("Other");
        var plain = Member(owner, new Method("Read", owner, [], default) { DeclaringType = owner });
        var generic = new Method("Read", owner, [], default) { DeclaringType = owner };
        var closed = Member(owner, generic);
        var key = closed.Signature.Key with { Arguments = [owner] };
        closed = closed with { Signature = closed.Signature with { Key = key } };
        var other = Member(unrelated, new Method("Read__1", unrelated, [], default) { DeclaringType = unrelated });
        var together = Type(owner, members: [closed, plain]);

        Assert.Equal("Read", Choose(Type(owner, members: [closed])).Signatures[key].Name);
        Assert.Equal("Read__1", Choose(together).Signatures[key].Name);
        var composed = Choose(Type(unrelated, members: [other]), together);
        Assert.Equal("Read__1", composed.Signatures[key].Name);
        Assert.Equal("Read", composed.Signatures[plain.Signature.Key].Name);
    }

    [Fact]
    public void OnlyReadersOfTheSameStoredValueShareAnImplementation()
    {
        var owner = HandBuiltModel.Class("Source");
        var first = new Field("first", owner, default, default) { DeclaringType = owner };
        var second = new Field("second", owner, default, default) { DeclaringType = owner };
        ClosedMember reader(Field field)
        {
            var slot = new TypeParameter("N", 0, new Scope(null), owner) { Domain = owner };
            var member = Member(owner, MemberBody.ValueSlot(slot, owner).Declaration);
            return member with { Body = new LoweredBody(slot, [], null, new LoweredBlock(slot), new BodyReferences([], [], [field])) };
        }

        var read = reader(first);
        var alias = reader(first);
        var other = reader(second);
        var result = Choose(Type(owner, [new ClosedField(first, owner, null), new ClosedField(second, owner, null)], [read, alias, other]));

        Assert.Equal(read.Signature.Key, result.Signatures[alias.Signature.Key].SharedReader);
        Assert.Equal(result.Signatures[read.Signature.Key].Name, result.Signatures[alias.Signature.Key].Name);
        Assert.NotEqual(result.Signatures[read.Signature.Key].Name, result.Signatures[other.Signature.Key].Name);
    }

    [Fact]
    public void AnOperatorNeedsANamedTargetOnlyWhenBothEndpointsSupplyTheSameConversion()
    {
        var owner = HandBuiltModel.Struct("Distance");
        var other = HandBuiltModel.Struct("Length");
        var left = Member(owner, HandBuiltModel.Conversion(owner, owner, other, isImplicit: false));
        var right = Member(other, HandBuiltModel.Conversion(other, owner, other, isImplicit: false));
        var type = Type(owner, members: [left]);

        var single = Choose(type, Type(other));
        var both = Choose(type, Type(other, members: [right]));

        Assert.Equal(MemberForm.Operator, single.Signatures[left.Signature.Key].Form);
        Assert.Equal(MemberForm.Method, both.Signatures[left.Signature.Key].Form);
        Assert.Equal(MemberForm.Method, both.Signatures[right.Signature.Key].Form);
    }

    private static ClosedMember Clone(ClassType owner)
    {
        owner.DerivedClone = new Method("Clone", owner, [], default) { DeclaringType = owner, IsDerivedClone = true };
        return Member(owner, owner.DerivedClone);
    }

    private static ClosedMember Member(MemberType owner, Method method, ImmutableArray<IMistType>? parameters = null)
    {
        var key = new MethodKey(method, owner, []);
        var signature = new ClosedSignature(key, TypeSubstitution.Empty, method.ReturnType,
            parameters ?? [.. method.ParametersList.Select(item => item.Type)], null);
        return new ClosedMember(signature, new LoweredBody(method, [], null, new LoweredBlock(null), new BodyReferences([], [], [])));
    }

    private static ClosedType Type(MemberType owner, ImmutableArray<ClosedField> fields = default, ImmutableArray<ClosedMember> members = default)
    {
        var table = new MemberTable(owner, null, fields.IsDefault ? [] : fields, [], [], []);
        return new ClosedType(owner, owner, table, members.IsDefault ? [] : members, []);
    }

    private static Representation Choose(params ClosedType[] declarations)
    {
        var program = new ClosedProgram(null, [.. declarations], [.. declarations.Select(item => item.Type)], []);
        return Representation.Choose(new AnalyzedProgram(program, [], []));
    }
}