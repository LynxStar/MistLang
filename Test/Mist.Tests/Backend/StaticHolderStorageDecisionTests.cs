using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class StaticHolderStorageDecisionTests
{
    private readonly HandBuiltSlots slots = new();

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    public void OnlyAStaticMemberOfAValueRoutedTypeLivesInItsHolder(bool isStatic, bool routed, bool held)
    {
        var counter = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("Counter<>"), "N", slots.Int);
        var modifiers = new MemberModifiers { IsStatic = isStatic };
        var field = new Field("hits", slots.Int, OwnershipKind.Unrestricted, modifiers) { DeclaringType = counter };
        var property = new Property("Next", slots.Int, modifiers) { DeclaringType = counter };
        var constructor = new Constructor(counter.Name, counter, [], modifiers) { DeclaringType = counter };
        using var routes = SlotRoutes.Enter(routed ? [counter.TypeParametersList[0]] : []);

        Assert.Equal(held, StaticHolders.IsHeld(field, counter));
        Assert.Equal(held, StaticHolders.IsHeld(property, counter));
        Assert.Equal(held, StaticHolders.IsHeld(constructor));
    }

    [Fact]
    public void TheReadOfASlotThroughItsTypeIsNotStorage()
    {
        var ring = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "Capacity", slots.Int);
        var capacity = ring.TypeParametersList[0];
        var projection = new Property(capacity.Name, slots.Int, new MemberModifiers { IsStatic = true })
        {
            DeclaringType = ring,
            ProjectedParameter = capacity,
        };
        using var routes = SlotRoutes.Enter([capacity]);

        Assert.True(StaticHolders.Keeps(ring));
        Assert.False(StaticHolders.IsHeld(projection, ring));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyAStaticAncestorMethodTakesTheHolderOfTheStructThatAbsorbsIt(bool isStatic)
    {
        var ancestor = HandBuiltModel.Struct("Base");
        var outer = Absorbing(ancestor);
        using var routes = SlotRoutes.Enter([outer.TypeParametersList[0]]);

        Assert.Same(isStatic ? outer : null, StaticHolders.AbsorbingHolder(Read(ancestor, isStatic), outer));
    }

    [Fact]
    public void AnEnclosingStructsStaticIsNotAbsorbedByANestedStructThatCarriesItsSlot()
    {
        var enclosing = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Outer<>"), "N", slots.Int);
        var nested = new StructType("Cell", "Probe", new Scope(enclosing.Scope), enclosing, null);
        var method = Read(enclosing);
        var call = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), [], slots.Int, method, null);
        using var routes = SlotRoutes.Enter([enclosing.TypeParametersList[0]]);

        Assert.True(StaticHolders.Keeps(nested));
        Assert.Null(StaticHolders.ImplicitCallHolder(call, nested));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OnlyABareMethodGroupTakesItsHolderFromTheCurrentStruct(bool qualified)
    {
        var ancestor = HandBuiltModel.Struct("Base");
        var outer = Absorbing(ancestor);
        var receiver = qualified ? new TypeReferenceExpression(HandBuiltModel.Node(), slots.Closed(outer, slots.Literal(10))) : null;
        var group = new FunctionReferenceExpression(HandBuiltModel.Node(), receiver, Read(ancestor), new FunctionType([], slots.Int));
        using var routes = SlotRoutes.Enter([outer.TypeParametersList[0]]);

        Assert.Same(qualified ? null : outer, StaticHolders.ImplicitCallHolder(group, outer));
    }

    [Fact]
    public void AStampedSlotIsKeyedAndComparedByFieldsThoughItsStructDeclaresAnEquality()
    {
        var slot = EquatablePoint();
        const string supplied = "new MistStatics.Value<Point>(a)";
        const string expected = "new MistStatics.Value<Point>(b)";

        Assert.Equal("MistStatics.Value<Point>", StaticHolders.KeyType([slot]));
        Assert.Equal("new MistStatics.Value<Point>(__P)", StaticHolders.Key([slot]));
        Assert.Equal("key.Of", StaticHolders.Unpacked([slot], "key"));
        Assert.Equal($"{supplied}.Equals({expected})", StaticHolders.ValuesEqual(slot, "a", "b"));
    }

    [Fact]
    public void OnlyAComparisonThatNamesTheRuntimeAsksForItToBeWritten()
    {
        var slot = EquatablePoint();
        StaticHolders.Reset();

        _ = StaticHolders.ValuesEqual(slots.Dependent("N"), "a", "b");
        Assert.False(StaticHolders.Used());

        _ = StaticHolders.ValuesEqual(slot, "a", "b");
        Assert.True(StaticHolders.Used());

        StaticHolders.Reset();
    }

    private StructType Absorbing(StructType ancestor)
    {
        var outer = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Outer<>"), "M", slots.Int);
        outer.BaseType = ancestor;
        return outer;
    }

    private Method Read(StructType declaring, bool isStatic = true)
    {
        return new Method("Read", slots.Int, [], new MemberModifiers { IsStatic = isStatic }) { DeclaringType = declaring };
    }

    private TypeParameter EquatablePoint()
    {
        var int32 = new StructType("Int32", "Standard", null, null, null) { Modifiers = new MemberModifiers { IsIntrinsic = true, IsReadonly = true } };
        var point = new StructType("Point", "Probe", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsReadonly = true } };
        point.FieldsList.Add(new Field("X", int32, OwnershipKind.Unrestricted, new MemberModifiers { IsReadonly = true }) { DeclaringType = point });
        var equatable = new AbstractType("IEquatable<>", "System", new Scope(null), null, null);
        equatable.TypeParametersList.Add(new TypeParameter("T", 0, equatable.Scope, equatable));
        point.BaseAbstractTypes.Add(slots.Closed(equatable, point));
        point.MethodsList.Add(new Method("Equals", new HandBuiltModel().Type("Boolean"), [new Parameter("other", point)], new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = point,
        });
        return HandBuiltSlots.Generic(HandBuiltModel.Class("Tally<>"), "P", point).TypeParametersList[0];
    }
}