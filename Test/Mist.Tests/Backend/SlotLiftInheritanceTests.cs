using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class SlotLiftInheritanceTests
{
    private readonly HandBuiltModel built = new();

    [Fact]
    public void ADerivedAbstract_LiftsTheSlotItInherits_AndPassesItToItsBase()
    {
        var bag = Abstract("IBag", "Element");
        var named = Abstract("INamedBag", null, bag);

        Assert.Same(bag.TypeSlotsList[0], Assert.Single(SlotLift.Lifted(named)));
        Assert.Equal("INamedBag<Element>", TypeEmitter.EmitTypeName(named));
        Assert.Equal("Probe.IBag<Element>", TypeNameEmitter.Emit(SlotLift.Base(bag, named)!));
    }

    [Fact]
    public void AConformerOfADerivedAbstract_PassesItsFillerForTheInheritedSlot()
    {
        var bag = Abstract("IBag", "Element");
        var named = Abstract("INamedBag", null, bag);
        var strings = Conformer(named);

        Assert.Equal("Probe.INamedBag<string>", TypeNameEmitter.Emit(SlotLift.Base(named, strings)!));
    }

    [Fact]
    public void AGenericDerivedAbstract_KeepsItsWrittenParametersFirst()
    {
        var bag = Abstract("IBag", "Element");
        var keyed = Abstract("IKeyedBag<>", null, bag);
        keyed.TypeParametersList.Add(new TypeParameter("K", 0, keyed.Scope, keyed));

        Assert.Equal("IKeyedBag<K, Element>", TypeEmitter.EmitTypeName(keyed));
        Assert.Equal("Probe.IBag<Element>", TypeNameEmitter.Emit(SlotLift.Base(bag, keyed)!));
    }

    [Fact]
    public void OwnSlotsComeFirst_ThenInheritedOnesInReachOrder_ThroughEveryLevel()
    {
        var first = Abstract("IFirst", "F");
        var deeper = Abstract("IDeeper", "D");
        var second = Abstract("ISecond", "S", deeper);
        var own = Abstract("IOwn", "O", first, second);

        Assert.Equal(["O", "F", "S", "D"], SlotLift.Lifted(own).Select(slot => slot.Name));
        Assert.Equal("Probe.ISecond<S, D>", TypeNameEmitter.Emit(SlotLift.Base(second, own)!));
    }

    [Fact]
    public void ADiamond_LiftsTheSharedSlotOnce()
    {
        var a = Abstract("IA", "E");
        var b = Abstract("IB", null, a);
        var c = Abstract("IC", null, a);
        var d = Abstract("ID", null, b, c);

        Assert.Same(a.TypeSlotsList[0], Assert.Single(SlotLift.Lifted(d)));
        Assert.Equal("Probe.IC<E>", TypeNameEmitter.Emit(SlotLift.Base(c, d)!));
    }

    [Fact]
    public void CoincidingSlotNames_ShareOneParameter_AndAnOwnSlotShadowsAnInheritedOne()
    {
        var a = Abstract("IA", "E");
        var x = Abstract("IX", "E");
        var both = Abstract("IBoth", null, a, x);
        var shadowing = Abstract("IShadow", "E", a);

        Assert.Same(a.TypeSlotsList[0], Assert.Single(SlotLift.Lifted(both)));
        Assert.Equal("Probe.IX<E>", TypeNameEmitter.Emit(SlotLift.Base(x, both)!));
        Assert.Same(shadowing.TypeSlotsList[0], Assert.Single(SlotLift.Lifted(shadowing)));
        Assert.Equal("Probe.IA<E>", TypeNameEmitter.Emit(SlotLift.Base(a, shadowing)!));
    }

    [Fact]
    public void AnInheritedSlotsBound_IsRestatedOnTheDerivedInterface()
    {
        var shown = Abstract("IShow");
        var producer = Abstract("IProducer", "Output");
        producer.TypeSlotsList[0].ConstraintsList.Add(new TypeConstraint(shown));
        var named = Abstract("INamedProducer", null, producer);

        Assert.Equal(["where Output : IShow"], ConstraintEmitter.Lines(TypeEmitter.Parameters(named), liftSlots: false));
    }

    [Theory]
    [InlineData(false, "where Output : class, Probe.IEq<int>, new()")]
    [InlineData(true, "where Output : class, Probe.IEq<string>, Probe.IEq<int>, new()")]
    public void AnInheritedSlotsBound_IsClosedAsTheDerivedInterfaceInheritsItsAbstract(bool twice, string expected)
    {
        var equal = Abstract("IEq<>");
        equal.TypeParametersList.Add(new TypeParameter("K", 0, equal.Scope, equal));
        var maker = Abstract("IMake<>", "Output");
        maker.TypeParametersList.Add(new TypeParameter("K", 0, maker.Scope, maker));
        maker.TypeSlotsList[0].ConstraintsList.AddRange(
            [new KeywordConstraint(TypeParameterConstraintKind.Class), new TypeConstraint(new ConstructedType(equal, [maker.TypeParametersList[0]])), new ConstructorConstraint([])]);
        var middle = Abstract("IMiddle<>");
        middle.TypeParametersList.Add(new TypeParameter("Q", 0, middle.Scope, middle));
        middle.BaseAbstractTypes.Add(new ConstructedType(maker, [middle.TypeParametersList[0]]));
        var more = Abstract("IMore", null, new ConstructedType(middle, [built.Type("Int32")]));
        if(twice)
        {
            more.BaseAbstractTypes.Add(new ConstructedType(maker, [built.Type("String")]));
        }

        Assert.Equal([expected], ConstraintEmitter.Lines(TypeEmitter.Parameters(more), liftSlots: false, inheriting: more));
        Assert.Equal(["where Output : class, Probe.IEq<K>, new()"], ConstraintEmitter.Lines(TypeEmitter.Parameters(maker), liftSlots: false, inheriting: maker));
    }

    [Theory]
    [InlineData(1, "where __associated_0 : class, Probe.IEq<int>, new()")]
    [InlineData(2, "where __associated_0 : class, Probe.IEq<int>, Probe.IEq<string>, new()")]
    public void AParameterThatReachesASlotAtTwoClosings_BoundsItsOneParameterByBoth(int closings, string expected)
    {
        var equal = Abstract("IEq<>");
        equal.TypeParametersList.Add(new TypeParameter("K", 0, equal.Scope, equal));
        var maker = Abstract("IMake<>", "Output");
        maker.TypeParametersList.Add(new TypeParameter("K", 0, maker.Scope, maker));
        maker.TypeSlotsList[0].ConstraintsList.AddRange(
            [new KeywordConstraint(TypeParameterConstraintKind.Class), new TypeConstraint(new ConstructedType(equal, [maker.TypeParametersList[0]])), new ConstructorConstraint([])]);
        var both = Abstract("IBoth", null, [.. new[] { "Int32", "String" }.Take(closings).Select(key => new ConstructedType(maker, [built.Type(key)]))]);
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        parameter.ConstraintsList.Add(new TypeConstraint(both));

        var line = ConstraintEmitter.Lines([parameter], liftSlots: true)[^1];

        Assert.Equal(expected, line.Replace(SlotLift.Name(SlotLift.Synthesized([parameter])[0]), "__associated_0", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("IX", "IY", "IX, IY")]
    [InlineData("", "IY new", "IY, new()")]
    [InlineData("class IX", "Dog", "Dog, IX")]
    [InlineData("Animal", "Dog", "Dog")]
    [InlineData("IX new", "struct", "struct, IX")]
    [InlineData("struct IX", "stampable", "unmanaged, IX")]
    public void SlotsThatShareOneParameter_BoundItByAllTheirConstraints(string first, string second, string expected)
    {
        var animal = new ClassType("Animal", "Probe", new Scope(null), null, null);
        var dog = new ClassType("Dog", "Probe", new Scope(null), null, null) { BaseType = animal };
        var (x, y) = (Abstract("IX"), Abstract("IY"));
        var (a, b) = (bounded("IA", first), bounded("IB", second));
        var both = Abstract("IBoth", null, a, b);
        var shadowing = bounded("IShadow", second, a);
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        parameter.ConstraintsList.Add(new TypeConstraint(both));

        Assert.Equal([$"where E : {expected}"], ConstraintEmitter.Lines(TypeEmitter.Parameters(both), liftSlots: false, inheriting: both));
        Assert.Equal(sorted(expected), sorted(Assert.Single(ConstraintEmitter.Lines(TypeEmitter.Parameters(shadowing), liftSlots: false, inheriting: shadowing))["where E : ".Length..]));
        Assert.EndsWith($" : {expected}", ConstraintEmitter.Lines([parameter], liftSlots: true)[^1], StringComparison.Ordinal);

        AbstractType bounded(string name, string constraints, params MistType[] bases)
        {
            var type = Abstract(name, "E", bases);
            type.TypeSlotsList[0].ConstraintsList.AddRange(constraints.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(constraint => (TypeParameterConstraint)(constraint switch
            {
                "class" => new KeywordConstraint(TypeParameterConstraintKind.Class),
                "struct" => new KeywordConstraint(TypeParameterConstraintKind.Struct),
                "stampable" => new KeywordConstraint(TypeParameterConstraintKind.Stampable),
                "new" => new ConstructorConstraint([]),
                "IX" => new TypeConstraint(x),
                "IY" => new TypeConstraint(y),
                "Dog" => new TypeConstraint(dog),
                _ => new TypeConstraint(animal),
            })));
            return type;
        }

        static IEnumerable<string> sorted(string parts)
        {
            return parts.Split(", ").Order(StringComparer.Ordinal);
        }
    }

    [Fact]
    public void AMethodConstrainedToADerivedAbstract_SynthesizesTheInheritedSlot_AndACallSuppliesTheFiller()
    {
        var bag = Abstract("IBag", "Element");
        var named = Abstract("INamedBag", null, bag);
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        parameter.ConstraintsList.Add(new TypeConstraint(named));
        var strings = Conformer(named);

        Assert.Equal("Probe.INamedBag<Element>", TypeNameEmitter.Emit(SlotLift.Constraint(named)));
        Assert.Same(bag.TypeSlotsList[0], Assert.Single(SlotLift.Synthesized([parameter])).Slot);
        Assert.Same(built.Type("String"), Assert.Single(SlotLift.Fillers([strings], [parameter])));
    }

    [Fact]
    public void TheSlotOfAClrProjectedBase_IsNotLiftedOntoTheDeriver()
    {
        var enumerable = new AbstractType("IEnumerable<>", "Standard", new Scope(null), null, null);
        enumerable.TypeParametersList.Add(new TypeParameter("TElement", 0, enumerable.Scope, enumerable));
        enumerable.TypeSlotsList.Add(new TypeSlot("Enumerator", 0, enumerable.Scope, enumerable));
        var sequence = Abstract("ISequence", null, new ConstructedType(enumerable, [built.Type("Int32")]));

        Assert.Empty(SlotLift.Lifted(sequence));
    }

    private static AbstractType Abstract(string name, string? slot = null, params MistType[] bases)
    {
        var type = new AbstractType(name, "Probe", new Scope(null), null, null);

        if(slot is not null)
        {
            type.TypeSlotsList.Add(new TypeSlot(slot, 0, type.Scope, type));
        }

        type.BaseAbstractTypes.AddRange(bases);
        return type;
    }

    private ClassType Conformer(AbstractType abstractType)
    {
        var conformer = HandBuiltModel.Class("Strings");
        conformer.BaseAbstractTypes.Add(abstractType);
        conformer.NestedTypes.Add(new TypeAlias("Element", "Probe", new Scope(null), conformer, null!) { AliasedType = built.Type("String") });
        return conformer;
    }
}