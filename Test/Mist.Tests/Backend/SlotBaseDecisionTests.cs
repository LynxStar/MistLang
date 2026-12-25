using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class SlotBaseDecisionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly ClassType pair;
    private readonly StructType tag;
    private readonly AbstractType sized;
    private readonly ClassType ring;

    public SlotBaseDecisionTests()
    {
        pair = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("P<,>"), "A", slots.Int);
        pair.TypeParametersList.Add(new TypeParameter("B", 1, pair.Scope, pair) { IsDependent = true, Domain = (MistType)slots.Int });
        tag = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Tag<>"), "N", slots.Int);
        sized = (AbstractType)HandBuiltSlots.Generic(new AbstractType("ISized<>", "Probe", new Scope(null), null, null), "N", slots.Int);
        ring = HandBuiltModel.Class("Ring<,>");
        ring.TypeParametersList.Add(new TypeParameter("T", 0, ring.Scope, ring));
        ring.TypeParametersList.Add(new TypeParameter("N", 1, ring.Scope, ring) { IsDependent = true, Domain = (MistType)slots.Int });
    }

    [Fact]
    public void AClosingHoldingUnknownInADependentSlotIsAskedOfAClassAStructAndAnAbstract()
    {
        Assert.NotNull(SlotBases.Asked(slots.Closed(pair, UnknownType.Instance, slots.Literal(3))));
        Assert.NotNull(SlotBases.Asked(slots.Closed(tag, UnknownType.Instance)));
        Assert.NotNull(SlotBases.Asked(slots.Closed(sized, UnknownType.Instance)));
        Assert.NotNull(SlotBases.Asked(slots.Closed(ring, slots.Refinements.String, UnknownType.Instance)));
    }

    [Fact]
    public void AClosingTheBaseCannotSpellIsNotAsked()
    {
        var stack = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Stack<>"), "N", slots.Int);
        stack.Modifiers = new MemberModifiers { IsRef = true };

        Assert.Null(SlotBases.Asked(slots.Closed(pair, slots.Literal(1), slots.Literal(3))));
        Assert.Null(SlotBases.Asked(slots.Closed(ring, UnknownType.Instance, UnknownType.Instance)));
        Assert.Null(SlotBases.Asked(slots.Closed(stack, UnknownType.Instance)));
    }

    [Fact]
    public void AnAskedClosingIsAnsweredOnlyWhereItsDeclarationHasTheBase()
    {
        var closing = slots.Closed(pair, UnknownType.Instance, UnknownType.Instance);

        using(SlotBases.Enter([pair], []))
        {
            Assert.Same(closing, SlotBases.Answered(closing));
        }

        using(SlotBases.Enter([], []))
        {
            Assert.Null(SlotBases.Answered(closing));
        }
    }

    [Fact]
    public void AReadOrATestOfALiteralSlotNeedsTheGettersAndATestOfUnknownsDoesNot()
    {
        var unknowns = slots.Closed(pair, UnknownType.Instance, UnknownType.Instance);
        var three = slots.Closed(pair, UnknownType.Instance, slots.Literal(3));
        var b = pair.TypeParametersList[1];
        var read = new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(unknowns, "p"), b.Name, slots.Int, member: new TypeResult(b));

        Assert.False(SlotBases.NeedsGetters(new TypeTestPattern(HandBuiltModel.Node(), unknowns, null), unknowns));
        Assert.True(SlotBases.NeedsGetters(new TypeTestPattern(HandBuiltModel.Node(), three, null), three));
        Assert.True(SlotBases.NeedsGetters(read, unknowns));
    }

    [Fact]
    public void AnAbstractsClosingNeverNeedsTheGettersSinceItsSlotIsNotReadThroughUnknown()
    {
        var three = slots.Closed(Pair(), UnknownType.Instance, slots.Literal(3));

        Assert.False(SlotBases.NeedsGetters(new TypeTestPattern(HandBuiltModel.Node(), three, null), three));
    }

    [Fact]
    public void ATestAgainstAnAbstractCountsWhereASlotIsCheckedOrSomeTypeReachesItTwice()
    {
        var abstractPair = Pair();
        var two = HandBuiltModel.Class("Two");
        var aggregate = new Dictionary<MemberType, IReadOnlyList<Aggregate>>(ReferenceEqualityComparer.Instance)
        {
            [two] = [new Aggregate(abstractPair, [slots.Closed(abstractPair, slots.Literal(1), slots.Literal(3)), slots.Closed(abstractPair, slots.Literal(2), slots.Literal(4))])],
        };

        using(SlotBases.Enter([abstractPair, pair], []))
        {
            Assert.True(SlotBases.Counts(slots.Closed(abstractPair, UnknownType.Instance, slots.Literal(3))));
            Assert.False(SlotBases.Counts(slots.Closed(abstractPair, UnknownType.Instance, UnknownType.Instance)));
            Assert.False(SlotBases.Counts(slots.Closed(pair, UnknownType.Instance, slots.Literal(3))));
        }

        using(SlotBases.Enter([abstractPair], [], aggregate))
        {
            Assert.True(SlotBases.Counts(slots.Closed(abstractPair, UnknownType.Instance, UnknownType.Instance)));
        }
    }

    [Fact]
    public void ATypeAnswersTheCountForAnAbstractItsOwnBaseListReachesAtMoreThanOneClosing()
    {
        var one = slots.Closed(sized, slots.Literal(1));
        var two = slots.Closed(sized, slots.Literal(2));
        var both = HandBuiltModel.Class("Both");
        both.BaseAbstractTypes.AddRange([one, two]);
        var single = HandBuiltModel.Class("Single");
        single.BaseAbstractTypes.Add(one);
        var asked = new HashSet<MemberType>([sized], ReferenceEqualityComparer.Instance);

        var aggregate = Assert.Single(SlotBases.AnsweredTwice(both, asked, null));
        Assert.Same(sized, aggregate.Abstract);
        Assert.Equal([one.FullyQualifiedName, two.FullyQualifiedName], aggregate.Closings.Select(closing => closing.FullyQualifiedName));
        Assert.Empty(SlotBases.AnsweredTwice(single, asked, null));
        Assert.Empty(SlotBases.AnsweredTwice(both, new HashSet<MemberType>(ReferenceEqualityComparer.Instance), null));
    }

    [Fact]
    public void AClassAddingAClosingToItsBaseClassesAnswersForBothAndOneAddingNoneInheritsTheAnswer()
    {
        var one = slots.Closed(sized, slots.Literal(1));
        var two = slots.Closed(sized, slots.Literal(2));
        var baseClass = HandBuiltModel.Class("Base");
        baseClass.BaseAbstractTypes.Add(one);
        var adding = HandBuiltModel.Class("Adding", baseClass);
        adding.BaseAbstractTypes.Add(two);
        var inheriting = HandBuiltModel.Class("Inheriting", baseClass);
        var asked = new HashSet<MemberType>([sized], ReferenceEqualityComparer.Instance);

        Assert.Equal(2, Assert.Single(SlotBases.AnsweredTwice(adding, asked, null)).Closings.Count);
        Assert.Empty(SlotBases.AnsweredTwice(inheriting, asked, null));
    }

    [Fact]
    public void AValueEntersAnAncestorsAnsweredClosingThroughObjectOrByTheStructConversionAndAKnownClassNeedsNeither()
    {
        var sub = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Sub<>"), "M", slots.Int);
        sub.BaseType = slots.Closed(tag, sub.TypeParametersList[0]);
        var wide = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("Wide<,>"), "M", slots.Int);
        wide.TypeParametersList.Add(new TypeParameter("K", 1, wide.Scope, wide) { IsDependent = true, Domain = (MistType)slots.Int });
        wide.BaseType = slots.Closed(pair, wide.TypeParametersList[0], wide.TypeParametersList[1]);
        var unknownTag = slots.Closed(tag, UnknownType.Instance);
        var unknownPair = slots.Closed(pair, UnknownType.Instance, UnknownType.Instance);

        using(SlotBases.Enter([tag, sub, pair, wide], []))
        {
            var sliced = SlotBases.Converting(slots.Closed(sub, UnknownType.Instance), unknownTag);
            Assert.Equal("ǀTo_ProbeǀTagǀ1", sliced?.Slicer);
            Assert.Null(sliced?.Ancestor);
            Assert.Equal(["ǀTo_ProbeǀTagǀ1"], SlotBases.Sliced(sub).Select(ancestor => SlotBases.Slicer(ancestor.Definition)));
            Assert.Equal(slots.Closed(tag, slots.Literal(4)).FullyQualifiedName, SlotBases.Converting(slots.Closed(sub, slots.Literal(4)), unknownTag)?.Ancestor?.FullyQualifiedName);

            var cast = SlotBases.Converting(slots.Closed(wide, UnknownType.Instance, slots.Literal(2)), unknownPair);
            Assert.Equal(unknownPair.FullyQualifiedName, cast?.Target.FullyQualifiedName);
            Assert.Null(cast?.Slicer);
            Assert.Null(cast?.Ancestor);
            Assert.Null(SlotBases.Converting(slots.Closed(wide, slots.Literal(1), slots.Literal(2)), unknownPair));
            Assert.Null(SlotBases.Converting(slots.Closed(sub, UnknownType.Instance), slots.Closed(sub, UnknownType.Instance)));
        }

        using(SlotBases.Enter([sub], []))
        {
            Assert.Null(SlotBases.Converting(slots.Closed(sub, UnknownType.Instance), unknownTag));
            Assert.Empty(SlotBases.Sliced(sub));
        }
    }

    [Fact]
    public void AValueEntersAValueRoutedAncestorsClosingByTheStructConversionWhichYieldsThatClosingOrByItsOwnOperatorFirst()
    {
        var sub = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Sub<>"), "M", slots.Int);
        sub.BaseType = slots.Closed(tag, sub.TypeParametersList[0]);
        var unknownTag = slots.Closed(tag, UnknownType.Instance);
        var unknownSub = slots.Closed(sub, UnknownType.Instance);

        using(SlotRoutes.Enter([tag.TypeParametersList[0]]))
        {
            using(SlotBases.Enter([sub], []))
            {
                var ancestor = Assert.Single(SlotBases.Sliced(sub));
                Assert.Equal("ǀTo_ProbeǀTagǀ1", SlotBases.Slicer(ancestor.Definition));
                Assert.Equal(unknownTag.FullyQualifiedName, SlotBases.Slice(ancestor)?.FullyQualifiedName);

                var sliced = SlotBases.Converting(unknownSub, unknownTag);
                Assert.Equal("ǀTo_ProbeǀTagǀ1", sliced?.Slicer);
                Assert.Equal(unknownSub.FullyQualifiedName, sliced?.Source?.FullyQualifiedName);
                Assert.Equal(unknownTag.FullyQualifiedName, sliced?.Target.FullyQualifiedName);

                var known = SlotBases.Converting(slots.Closed(sub, slots.Literal(4)), unknownTag);
                Assert.Equal(slots.Closed(tag, slots.Literal(4)).FullyQualifiedName, known?.Ancestor?.FullyQualifiedName);
                Assert.Null(known?.Slicer);

                Assert.Null(SlotBases.Converting(slots.Closed(tag, slots.Literal(4)), unknownTag));
                Assert.Null(SlotBases.Converting(unknownSub, slots.Closed(tag, slots.Literal(4))));
            }

            using(SlotBases.Enter([], []))
            {
                Assert.Empty(SlotBases.Sliced(sub));
            }
        }

        using(SlotBases.Enter([sub], []))
        {
            Assert.Empty(SlotBases.Sliced(sub));
            Assert.Null(SlotBases.Converting(unknownSub, unknownTag));
        }
    }

    [Fact]
    public void ADerivedStructEntersAValueRoutedAncestorAtAnotherClosingByItsOperatorAndThenReclosesToTheTargetsCarriers()
    {
        var sub = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Sub<>"), "M", slots.Int);
        sub.BaseType = slots.Closed(tag, sub.TypeParametersList[0]);
        var fixedSub = HandBuiltModel.Struct("Fixed");
        fixedSub.BaseType = slots.Closed(tag, slots.Literal(5));
        var nine = slots.Closed(tag, slots.Literal(9));

        using(SlotRoutes.Enter([tag.TypeParametersList[0]]))
        {
            using(SlotBases.Enter([], []))
            {
                var reclosed = SlotBases.Converting(slots.Closed(sub, slots.Literal(4)), nine);
                Assert.Equal(slots.Closed(tag, slots.Literal(4)).FullyQualifiedName, reclosed?.Ancestor?.FullyQualifiedName);
                Assert.Equal(nine.FullyQualifiedName, reclosed?.Target.FullyQualifiedName);
                Assert.Null(reclosed?.Slicer);
                Assert.EndsWith($")).{SlotAnchors.Reencode}<Const_9>()", SlotBases.Entering(reclosed!).Closing);

                var literal = SlotBases.Converting(fixedSub, nine);
                Assert.Equal(slots.Closed(tag, slots.Literal(5)).FullyQualifiedName, literal?.Ancestor?.FullyQualifiedName);

                var same = SlotBases.Converting(slots.Closed(sub, slots.Literal(9)), nine);
                Assert.Equal(nine.FullyQualifiedName, same?.Ancestor?.FullyQualifiedName);
                Assert.DoesNotContain(SlotAnchors.Reencode, SlotBases.Entering(same!).Closing, StringComparison.Ordinal);

                Assert.Null(SlotBases.Converting(slots.Closed(tag, slots.Literal(4)), nine));
                Assert.Null(SlotBases.Converting(slots.Closed(sub, slots.Literal(4)), slots.Closed(sub, slots.Literal(9))));
            }
        }

        using(SlotBases.Enter([], []))
        {
            Assert.Null(SlotBases.Converting(slots.Closed(sub, slots.Literal(4)), nine));
        }
    }

    [Fact]
    public void ATupleElementEnteringAnAncestorsClosingOfUnknownTakesTheElementsOwnSlot()
    {
        var sub = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Sub<>"), "M", slots.Int);
        sub.BaseType = slots.Closed(tag, sub.TypeParametersList[0]);
        var unknownTag = slots.Closed(tag, UnknownType.Instance);
        var unknownSub = slots.Closed(sub, UnknownType.Instance);
        var entered = new TupleType([unknownTag, slots.Int]);

        using(SlotBases.Enter([tag, sub], []))
        {
            _ = Assert.NotNull(BodyEmitter.EnteringBase(unknownSub, TypeNameEmitter.TupleSlots(entered)![0]));
            Assert.NotNull(UnionEntry.Decomposed(new TupleType([unknownSub, slots.Int]), entered, "p"));

            Assert.Null(BodyEmitter.EnteringBase(unknownTag, TypeNameEmitter.TupleSlots(entered)![0]));
            Assert.Null(UnionEntry.Decomposed(entered, entered, "p"));
        }
    }

    [Fact]
    public void ADerivedValueEntersAnOptionalOrAUnionOfItsAncestorsClosingThroughThatClosingAndNoOtherValueIsConverted()
    {
        var sub = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Sub<>"), "M", slots.Int);
        sub.BaseType = slots.Closed(tag, sub.TypeParametersList[0]);
        var unknownTag = slots.Closed(tag, UnknownType.Instance);
        var unknownSub = slots.Closed(sub, UnknownType.Instance);
        var built = slots.Refinements.Built;
        var optional = built.Interner.GetOrCreateUnionType([unknownTag, built.Type("Void")]);
        var union = built.Interner.GetOrCreateUnionType([unknownTag, slots.Refinements.String]);

        using(SlotRoutes.Enter([tag.TypeParametersList[0]]))
        {
            using(SlotBases.Enter([sub], []))
            {
                var direct = BodyEmitter.EnteringBase(unknownSub, unknownTag);
                Assert.Equal(SlotBases.Entering(SlotBases.Converting(unknownSub, unknownTag)!), direct);

                var present = BodyEmitter.EnteringBase(unknownSub, optional);
                Assert.Equal(("((Probe.Tag<Anchor_Integral_Min_Max>?)(" + direct!.Value.Opening, direct.Value.Closing + "))"), present);

                var arm = Assert.NotNull(BodyEmitter.EnteringBase(unknownSub, union));
                Assert.EndsWith("(" + direct.Value.Opening, arm.Opening);
                Assert.Equal(direct.Value.Closing + ")", arm.Closing);

                Assert.Null(BodyEmitter.EnteringBase(unknownTag, unknownTag));
                Assert.Null(BodyEmitter.EnteringBase(unknownTag, optional));
                Assert.Null(BodyEmitter.EnteringBase(unknownTag, union));
                Assert.Null(BodyEmitter.EnteringBase(slots.Refinements.String, union));
            }
        }
    }

    [Fact]
    public void ANarrowedReadOfAnOptionalOfAnAnsweredStructClosingIsACopyOfTheBoxAndOfAValueRoutedOneIsItsValue()
    {
        var unknownTag = slots.Closed(tag, UnknownType.Instance);
        var unknownPair = slots.Closed(pair, UnknownType.Instance, UnknownType.Instance);
        var built = slots.Refinements.Built;
        var o = new LocalVariable("o", built.Interner.GetOrCreateUnionType([unknownTag, built.Type("Void")]));
        var p = new LocalVariable("p", built.Interner.GetOrCreateUnionType([unknownPair, built.Type("Void")]));
        var narrowed = new LocalReferenceExpression(HandBuiltModel.Node(), o, unknownTag);
        var whole = HandBuiltRefinements.Read(o);
        var narrowedClass = new LocalReferenceExpression(HandBuiltModel.Node(), p, unknownPair);

        using(SlotBases.Enter([tag, pair], []))
        {
            Assert.True(SlotBases.Copies(narrowed));
            Assert.Equal("o.ǀCopy", BodyEmitter.LocalRead(narrowed));
            Assert.False(SlotBases.Copies(whole));
            Assert.Equal("o", BodyEmitter.LocalRead(whole));
            Assert.False(SlotBases.Copies(narrowedClass));
            Assert.Equal("p", BodyEmitter.LocalRead(narrowedClass));
        }

        using(SlotRoutes.Enter([tag.TypeParametersList[0]]))
        {
            using(SlotBases.Enter([tag], []))
            {
                Assert.False(SlotBases.Copies(narrowed));
                Assert.Equal("o.Value", BodyEmitter.LocalRead(narrowed));
            }
        }
    }

    [Fact]
    public void ANarrowedOptionalOfAStructAWriteCanChangeIsReadInPlaceWhereItIsALocationAndOtherwiseAsItIsRead()
    {
        var unknownTag = slots.Closed(tag, UnknownType.Instance);
        var unknownPair = slots.Closed(pair, UnknownType.Instance, UnknownType.Instance);
        var point = HandBuiltModel.Struct("Point");
        var frozen = HandBuiltModel.Struct("Frozen");
        frozen.Modifiers = new MemberModifiers { IsReadonly = true };
        var built = slots.Refinements.Built;
        var o = new LocalVariable("o", built.Interner.GetOrCreateUnionType([unknownTag, built.Type("Void")]));
        var p = new LocalVariable("p", built.Interner.GetOrCreateUnionType([unknownPair, built.Type("Void")]));
        var s = new LocalVariable("s", built.Interner.GetOrCreateUnionType([point, built.Type("Void")]));
        var f = new LocalVariable("f", built.Interner.GetOrCreateUnionType([frozen, built.Type("Void")]));
        var narrowed = new LocalReferenceExpression(HandBuiltModel.Node(), o, unknownTag);
        var narrowedClass = new LocalReferenceExpression(HandBuiltModel.Node(), p, unknownPair);
        var narrowedPoint = new LocalReferenceExpression(HandBuiltModel.Node(), s, point);
        var narrowedFrozen = new LocalReferenceExpression(HandBuiltModel.Node(), f, frozen);

        using(SlotBases.Enter([tag, pair], []))
        {
            Assert.Equal("o", BodyEmitter.LocalPlace(narrowed));
            Assert.Equal("p", BodyEmitter.LocalPlace(narrowedClass));
            Assert.Equal(inPlace("s"), BodyEmitter.LocalPlace(narrowedPoint));
            Assert.Equal("s.Value", BodyEmitter.LocalRead(narrowedPoint));
            Assert.Equal("s", BodyEmitter.LocalPlace(HandBuiltRefinements.Read(s)));
            Assert.Equal("f.Value", BodyEmitter.LocalPlace(narrowedFrozen));
        }

        using(SlotRoutes.Enter([tag.TypeParametersList[0]]))
        {
            using(SlotBases.Enter([tag], []))
            {
                Assert.Equal(inPlace("o"), BodyEmitter.LocalPlace(narrowed));
                Assert.Equal("o.Value", BodyEmitter.LocalRead(narrowed));
                Assert.Equal("o", BodyEmitter.LocalPlace(HandBuiltRefinements.Read(o)));
            }
        }

        static string inPlace(string local)
        {
            return $"(MistNullable.Value(ref {local}))";
        }
    }

    [Fact]
    public void AnArgumentPassedOneByOneToAParamsCollectionEntersItsElementAndACollectionHandedWholeEntersTheCollection()
    {
        var sub = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Sub<>"), "M", slots.Int);
        sub.BaseType = slots.Closed(tag, sub.TypeParametersList[0]);
        var unknownTag = slots.Closed(tag, UnknownType.Instance);
        var built = slots.Refinements.Built;
        var collection = built.Interner.GetOrCreateConstructedType(built.Type("Array<,>"), [unknownTag]);
        var first = new Parameter("k", slots.Int);
        var collecting = new Parameter("xs", collection) { IsFlattened = true };
        var derived = HandBuiltRefinements.Local(slots.Closed(sub, UnknownType.Instance), "d");
        var one = HandBuiltModel.Literal(slots.Int, 1);

        Assert.Equal((1, unknownTag), BodyEmitter.Collected([one, derived, derived], [first, collecting], [slots.Int, collection]));
        Assert.Equal((1, unknownTag), BodyEmitter.Collected([one, derived], [first, collecting], null));
        Assert.Null(BodyEmitter.Collected([one, HandBuiltRefinements.Local(collection, "all")], [first, collecting], [slots.Int, collection]));
        Assert.Null(BodyEmitter.Collected([one, derived], [first, new Parameter("x", unknownTag)], [slots.Int, unknownTag]));
    }

    [Fact]
    public void AValueEntersAnAncestorClosedWithAViewThroughItsConversionAndAnyOtherAncestorAsItIs()
    {
        var root = HandBuiltModel.Struct("Root<>");
        root.TypeParametersList.Add(new TypeParameter("T", 0, root.Scope, root));
        var bag = HandBuiltModel.Class("Bag<>");
        bag.TypeParametersList.Add(new TypeParameter("T", 0, bag.Scope, bag));
        var low = HandBuiltModel.Struct("Low");
        var view = slots.Closed(root, slots.Closed(bag, UnknownType.Instance));
        low.BaseType = view;
        var known = HandBuiltModel.Struct("Known");
        known.BaseType = slots.Closed(root, slots.Int);

        Assert.Equal(("((Probe.Root<dynamic>)(", "))"), BodyEmitter.EnteringBase(low, view));
        Assert.Null(BodyEmitter.EnteringBase(view, view));
        Assert.Null(BodyEmitter.EnteringBase(known, slots.Closed(root, slots.Int)));
    }

    [Fact]
    public void AncestorsOfOneNameInDifferentNamespacesTakeDistinctStructConversions()
    {
        var first = (StructType)HandBuiltSlots.Generic(new StructType("S<>", "NA", new Scope(null), null, null), "N", slots.Int);
        var second = (StructType)HandBuiltSlots.Generic(new StructType("S<>", "NB.Inner", new Scope(null), null, null), "N", slots.Int);
        second.BaseType = slots.Closed(first, second.TypeParametersList[0]);
        var most = (StructType)HandBuiltSlots.Generic(new StructType("C<>", "", new Scope(null), null, null), "N", slots.Int);
        most.BaseType = slots.Closed(second, most.TypeParametersList[0]);

        using(SlotBases.Enter([first, second, most], []))
        {
            Assert.Equal(["ǀTo_NAǀSǀ1", "ǀTo_NBǀInnerǀSǀ1"], SlotBases.Sliced(most).Select(ancestor => SlotBases.Slicer(ancestor.Definition)));
            Assert.Equal("ǀTo_NAǀSǀ1", SlotBases.Converting(slots.Closed(most, UnknownType.Instance), slots.Closed(first, UnknownType.Instance))?.Slicer);
            Assert.Equal("ǀTo_NBǀInnerǀSǀ1", SlotBases.Converting(slots.Closed(most, UnknownType.Instance), slots.Closed(second, UnknownType.Instance))?.Slicer);
            Assert.Equal("ǀTo_Cǀ1", SlotBases.Slicer(most));
        }
    }

    [Fact]
    public void DeclarationsOfOneNameAndDifferentAritiesTakeDistinctBasesAndStructConversions()
    {
        var one = (StructType)HandBuiltSlots.Generic(new StructType("S<>", "N", new Scope(null), null, null), "A", slots.Int);
        var two = (StructType)HandBuiltSlots.Generic(new StructType("S<,>", "N", new Scope(null), null, null), "A", slots.Int);
        two.TypeParametersList.Add(new TypeParameter("B", 1, two.Scope, two) { IsDependent = true, Domain = (MistType)slots.Int });
        two.BaseType = slots.Closed(one, two.TypeParametersList[0]);
        var most = (StructType)HandBuiltSlots.Generic(new StructType("C<>", "N", new Scope(null), null, null), "A", slots.Int);
        most.BaseType = slots.Closed(two, most.TypeParametersList[0], most.TypeParametersList[0]);

        using(SlotBases.Enter([one, two, most], []))
        {
            Assert.Equal("Sǀ1ǀAny", SlotBases.Declared(one));
            Assert.Equal("Sǀ2ǀAny", SlotBases.Declared(two));
            Assert.Equal("N.Sǀ2ǀAny", SlotBases.Spelled(slots.Closed(two, UnknownType.Instance, UnknownType.Instance)));
            Assert.Equal(["ǀTo_NǀSǀ1", "ǀTo_NǀSǀ2"], SlotBases.Sliced(most).Select(ancestor => SlotBases.Slicer(ancestor.Definition)));
            Assert.Equal("ǀTo_NǀSǀ2", SlotBases.Converting(slots.Closed(most, UnknownType.Instance), slots.Closed(two, UnknownType.Instance, UnknownType.Instance))?.Slicer);
        }
    }

    [Fact]
    public void OnlyAStructsBindingIsACopy()
    {
        Assert.True(SlotBases.IsCopied(slots.Closed(tag, UnknownType.Instance)));
        Assert.False(SlotBases.IsCopied(slots.Closed(pair, UnknownType.Instance, UnknownType.Instance)));
        Assert.False(SlotBases.IsCopied(slots.Closed(sized, UnknownType.Instance)));
    }

    [Fact]
    public void AMemberTheDeclarationOwnsIsForwardedAndOneAClassInheritsFromATypeTheClosingFixesIsReachedThere()
    {
        var parent = HandBuiltModel.Class("Parent");
        var generic = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("Gen<>"), "M", slots.Int);
        var unknown = slots.Closed(pair, UnknownType.Instance, UnknownType.Instance);
        var own = Field("Id", slots.Int, pair);
        var inherited = Field("Count", slots.Int, parent);
        var throughSlot = Field("Kept", slots.Int, generic);

        Assert.Null(BaseMembers.Owner(new Reach(own, unknown, [])));
        Assert.Equal(parent.FullyQualifiedName, BaseMembers.Owner(new Reach(inherited, unknown, [new ConstructedType(parent, [])]))?.FullyQualifiedName);
        Assert.Same(parent, BaseMembers.Owner(new Reach(inherited, unknown, null)));
        Assert.Null(BaseMembers.Owner(new Reach(throughSlot, unknown, [slots.Closed(generic, pair.TypeParametersList[0])])));
        Assert.NotNull(BaseMembers.Owner(new Reach(throughSlot, unknown, [slots.Closed(generic, slots.Literal(2))])));
        Assert.Null(BaseMembers.Owner(new Reach(throughSlot, unknown, null)));
    }

    [Theory]
    [InlineData("tuple")]
    [InlineData("parameter")]
    [InlineData("result")]
    [InlineData("union")]
    public void AMemberInheritedFromAnAncestorWhoseArgumentHoldsUnknownAtAnyDepthIsForwarded(string shape)
    {
        var holder = HandBuiltModel.Class("Holder<>");
        holder.TypeParametersList.Add(new TypeParameter("T", 0, holder.Scope, holder));
        var inherited = Field("Count", slots.Int, holder);
        var unknown = slots.Closed(pair, UnknownType.Instance, UnknownType.Instance);

        Assert.Null(BaseMembers.Owner(new Reach(inherited, unknown, [slots.Closed(holder, argument(pair.TypeParametersList[0]))])));
        Assert.NotNull(BaseMembers.Owner(new Reach(inherited, unknown, [slots.Closed(holder, argument(slots.Literal(5)))])));

        IMistType argument(IMistType slot)
        {
            var closing = slots.Closed(ring, slots.Int, slot);
            return shape switch
            {
                "tuple" => new TupleType([slots.Int, closing]),
                "parameter" => new FunctionType([closing], slots.Int),
                "result" => new FunctionType([slots.Int], closing),
                _ => slots.Refinements.Built.Interner.GetOrCreateUnionType([slots.Int, closing]),
            };
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFromEndIndexReachesItsIndexerAndTheCountItIsTakenFrom(bool inherited)
    {
        var parent = HandBuiltModel.Class("Parent");
        MemberType owner = inherited ? parent : pair;
        IReadOnlyList<ConstructedType> path = inherited ? [new ConstructedType(parent, [])] : [];
        var unknown = slots.Closed(pair, UnknownType.Instance, UnknownType.Instance);
        var receiver = HandBuiltRefinements.Local(unknown, "t");
        var indexer = new Indexer(slots.Int, [new Parameter("i", slots.Int)], default) { DeclaringType = pair };
        var count = new Property("Count", slots.Int, default) { DeclaringType = owner };
        var index = new IndexExpression(HandBuiltModel.Node(), receiver, HandBuiltModel.Literal(slots.Int, 1), slots.Int)
        {
            Indexer = indexer,
            FromEnd = new CountedIndexer(indexer, slots.Int, count) { CountPath = path },
        };

        var counted = BaseMembers.Of(BaseMembers.CountRead(index, receiver)!)!;

        Assert.Same(indexer, BaseMembers.Of(index)!.Member);
        Assert.Same(count, counted.Member);
        Assert.Equal(inherited ? parent.FullyQualifiedName : null, BaseMembers.Owner(counted)?.FullyQualifiedName);
    }

    [Fact]
    public void AStructForwardsEveryMemberItInheritsSinceItsBoxIsNoAncestorStruct()
    {
        var plain = HandBuiltModel.Struct("Plain");
        var generic = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Gen<>"), "M", slots.Int);
        var unknown = slots.Closed(tag, UnknownType.Instance);
        var fixedClosing = slots.Closed(generic, slots.Literal(4));
        var field = Field("Id", slots.Int, generic);
        var property = new Property("Held", slots.Int, default) { DeclaringType = generic };
        var method = new Method("Twice", slots.Int, [], default) { DeclaringType = generic };

        Assert.Null(BaseMembers.Owner(new Reach(field, unknown, [fixedClosing])));
        Assert.Null(BaseMembers.Owner(new Reach(property, unknown, [fixedClosing])));
        Assert.Null(BaseMembers.Owner(new Reach(method, unknown, [fixedClosing])));
        Assert.Null(BaseMembers.Owner(new Reach(Field("Tag", slots.Int, plain), unknown, [new ConstructedType(plain, [])])));
        Assert.Null(BaseMembers.Owner(new Reach(Field("Tag", slots.Int, plain), unknown, null)));
    }

    [Fact]
    public void AFieldWhoseTypeNamesADependentSlotIsSlottedAndAReadonlyOneIsNotWritable()
    {
        var readonlyTag = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Fixed<>"), "N", slots.Int);
        readonlyTag.Modifiers = new MemberModifiers { IsReadonly = true };
        var slot = tag.TypeParametersList[0];

        Assert.False(BaseMembers.IsSlotted(tag, slots.Int, []));
        Assert.True(BaseMembers.IsSlotted(tag, slots.Closed(tag, slot), []));
        Assert.False(BaseMembers.IsSlotted(ring, ring.TypeParametersList[0], []));
        Assert.True(BaseMembers.IsWritable(Field("Id", slots.Int, tag)));
        Assert.False(BaseMembers.IsWritable(Field("Kept", slots.Int, tag, new MemberModifiers { IsReadonly = true })));
        Assert.False(BaseMembers.IsWritable(Field("Id", slots.Int, readonlyTag)));
    }

    [Fact]
    public void EachForwardedMemberIsNamedForItsKindAndAnOverloadForItsPlace()
    {
        var id = Field("Id", slots.Int, tag);
        var held = Field("Held", slots.Closed(tag, tag.TypeParametersList[0]), tag);
        var count = new Property("Count", slots.Int, new MemberModifiers { Accessibility = Accessibility.Public }) { DeclaringType = tag };
        var get = Method("Get");
        var putInt = Method("Put", new Parameter("x", slots.Int));
        var putText = Method("Put", new Parameter("x", slots.Refinements.Bool));
        var forwarded = new Dictionary<MemberType, IReadOnlyList<Forwarded>>(ReferenceEqualityComparer.Instance)
        {
            [tag] = [new Forwarded(id, null), new Forwarded(held, null), new Forwarded(count, null), new Forwarded(get, null), new Forwarded(putInt, null), new Forwarded(putText, null)],
        };

        using(SlotBases.Enter([tag], [], forwarded: forwarded))
        {
            Assert.Equal(6, SlotBases.Forwards(tag).Count);
            Assert.Equal("ǀRef_Id", SlotBases.Forwarder(tag, id));
            Assert.Equal("ǀField_Held", SlotBases.Forwarder(tag, held));
            Assert.Equal("ǀProp_Count", SlotBases.Forwarder(tag, count));
            Assert.Equal("ǀCall_Get", SlotBases.Forwarder(tag, get));
            Assert.Equal("ǀCall_Put_4", SlotBases.Forwarder(tag, putInt));
            Assert.Equal("ǀCall_Put_5", SlotBases.Forwarder(tag, putText));
        }

        using(SlotBases.Enter([], [], forwarded: forwarded))
        {
            Assert.Empty(SlotBases.Forwards(tag));
        }
    }

    [Fact]
    public void ACallAFieldAPropertyAMethodGroupAndAnIndexReachedThroughAClosingOfUnknownNameTheirMember()
    {
        var unknown = slots.Closed(tag, UnknownType.Instance);
        var id = Field("Id", slots.Int, tag);
        var get = Method("Get");
        var count = new Property("Count", slots.Int, new MemberModifiers { Accessibility = Accessibility.Public }) { DeclaringType = tag };
        var indexer = new Indexer(slots.Int, [new Parameter("i", slots.Int)], new MemberModifiers { Accessibility = Accessibility.Public }) { DeclaringType = tag };
        var t = HandBuiltRefinements.Local(unknown, "t");
        var call = new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), t, "Get", slots.Int), [], slots.Int, get, []);
        var property = new MemberAccessExpression(HandBuiltModel.Node(), t, "Count", slots.Int, member: new PropertyResult(count, tag, []));
        var group = new FunctionReferenceExpression(HandBuiltModel.Node(), t, get, new FunctionType([], slots.Int));
        var index = new IndexExpression(HandBuiltModel.Node(), t, HandBuiltModel.Literal(slots.Int, 1), slots.Int) { Indexer = indexer };

        Assert.Same(get, BaseMembers.Of(call)!.Member);
        Assert.Same(id, BaseMembers.Of(Reached(unknown, id))!.Member);
        Assert.Same(count, BaseMembers.Of(property)!.Member);
        Assert.Same(get, BaseMembers.Of(group)!.Member);
        Assert.Same(indexer, BaseMembers.Of(index)!.Member);
        Assert.Equal(unknown.FullyQualifiedName, BaseMembers.Of(call)!.Closing.FullyQualifiedName);
        Assert.Null(BaseMembers.Of(Reached(slots.Closed(tag, slots.Literal(3)), id)));
        Assert.Null(BaseMembers.Of(Reached(unknown, Field("Shared", slots.Int, tag, new MemberModifiers { IsStatic = true }))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MembersThroughATypeParameterUseTheSelectedUnknownClosing(bool abstractConstraint)
    {
        MemberType owner = abstractConstraint ? sized : pair;
        var closing = abstractConstraint
            ? slots.Closed(sized, UnknownType.Instance)
            : slots.Closed(pair, UnknownType.Instance, slots.Literal(3));
        var known = slots.Closed(ring, slots.Int, slots.Literal(5));
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        parameter.ConstraintsList.AddRange([new TypeConstraint(known), new TypeConstraint(closing)]);
        var receiver = HandBuiltRefinements.Local(parameter, "t");
        var get = new Method("Get", slots.Int, [], default) { DeclaringType = owner };
        var count = new Property("Count", slots.Int, default) { DeclaringType = owner };
        var indexer = new Indexer(slots.Int, [new Parameter("i", slots.Int)], default) { DeclaringType = owner };
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), receiver, "Get", slots.Int);
        var call = new InvocationExpression(callee.Node, callee, [], slots.Int, get, []) { ReceiverPath = [closing] };
        var property = new MemberAccessExpression(callee.Node, receiver, "Count", slots.Int, member: new PropertyResult(count, owner, [closing]));
        var group = new FunctionReferenceExpression(callee.Node, receiver, get, new FunctionType([], slots.Int)) { ReceiverPath = [closing] };
        var index = new IndexExpression(callee.Node, receiver, HandBuiltModel.Literal(slots.Int, 1), slots.Int) { Indexer = indexer, ReceiverPath = [closing] };

        (Expression Site, object Member)[] accesses = [(call, get), (property, count), (group, get), (index, indexer)];

        foreach(var (site, member) in accesses)
        {
            var reach = Assert.IsType<Reach>(BaseMembers.Of(site));
            Assert.Same(closing, reach.Closing);
            Assert.Same(member, reach.Member);
            Assert.Empty(reach.Path!);
            Assert.True(reach.ThroughConstraint);
            Assert.Equal(abstractConstraint, BaseMembers.UsesConstraint(parameter, reach));
            Assert.False(BaseMembers.UsesConstraint(closing, reach));
        }

        Assert.Null(BaseMembers.Of(new InvocationExpression(callee.Node, callee, [], slots.Int, get, [])));
        Assert.Null(BaseMembers.Of(new InvocationExpression(callee.Node, callee, [], slots.Int, get, []) { ReceiverPath = [known] }));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MethodReferenceSharesStorageForAValueCapableUnknownConstraint(bool carrierRouted)
    {
        var closing = slots.Closed(sized, UnknownType.Instance);
        var method = new Method("Get", slots.Int, [], default) { DeclaringType = sized };
        var type = new TypeParameter("T", 0, new Scope(null), null);
        type.ConstraintsList.Add(new TypeConstraint(closing));
        var reach = new Reach(method, closing, [], ThroughConstraint: true);
        var byRef = new Parameter("borrowed", type, new(IsRef: true, Direction: ByRefDirection.Ref, IsReadonly: false, Ownership: default));
        var readOnly = new Parameter("held", type, new(IsRef: true, Direction: ByRefDirection.In, IsReadonly: true, Ownership: default));
        var holder = HandBuiltModel.Struct("Holder<>");
        holder.TypeParametersList.Add(new TypeParameter("Value", 0, holder.Scope, holder));
        var aggregate = new Parameter("holder", slots.Closed(holder, type), readOnly.Modifier);
        using var bases = SlotBases.Enter(carrierRouted ? [sized] : [], []);

        Assert.True(CapturedReceivers.Captures(new LocalVariable("value", type), reach));
        Assert.True(CapturedReceivers.Captures(new LocalVariable("borrowed", type) { IsRef = true, Parameter = byRef }, reach));
        Assert.True(CapturedReceivers.NeedsSharedStorage(byRef));
        Assert.True(CapturedReceivers.NeedsSharedStorage(readOnly));
        Assert.True(CapturedReceivers.NeedsSharedStorage(aggregate));
        Assert.False(CapturedReceivers.Captures(new LocalVariable("alias", type) { IsRef = true }, reach));
        Assert.False(CapturedReceivers.Captures(new LocalVariable("direct", closing), reach));
        Assert.False(CapturedReceivers.Captures(new LocalVariable("ordinary", type), reach with { ThroughConstraint = false }));
        type.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Class));
        Assert.False(CapturedReceivers.Captures(new LocalVariable("reference", type), reach));
    }

    [Fact]
    public void ForwardedCallsDisambiguateTheSelectedOrdinaryClosing()
    {
        var owner = Pair();
        owner.TypeParametersList[0].IsDependent = false;
        var get = new Method("Get", slots.Int, [], default) { DeclaringType = owner };
        var number = slots.Closed(owner, slots.Int, UnknownType.Instance);
        var text = slots.Closed(owner, slots.Refinements.String, UnknownType.Instance);
        var forwarded = new Dictionary<MemberType, IReadOnlyList<Forwarded>>(ReferenceEqualityComparer.Instance)
        {
            [owner] = [new Forwarded(get, [], ThroughConstraint: true)],
        };

        using(SlotBases.Enter([owner], [], forwarded: forwarded))
        {
            Assert.Equal("default(Probe.IPǀ2ǀAny<int>.ǀSlot_0)", BaseMembers.MarkerArgument(new Reach(get, number, [])));
            Assert.Equal("default(Probe.IPǀ2ǀAny<string>.ǀSlot_0)", BaseMembers.MarkerArgument(new Reach(get, text, [])));
        }
    }

    [Fact]
    public void ReachingAnInheritedMemberThroughAConstraintKeepsThePathFromThatClosing()
    {
        var closing = slots.Closed(sized, UnknownType.Instance);
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        parameter.ConstraintsList.Add(new TypeConstraint(closing));
        var parent = (AbstractType)HandBuiltSlots.Generic(new AbstractType("IParent<>", "Probe", new Scope(null), null, null), "N", slots.Int);
        var inherited = slots.Closed(parent, sized.TypeParametersList[0]);
        var get = new Method("Get", slots.Int, [], default) { DeclaringType = parent };
        var receiver = HandBuiltRefinements.Local(parameter, "t");
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), receiver, "Get", slots.Int);
        var call = new InvocationExpression(callee.Node, callee, [], slots.Int, get, []) { ReceiverPath = [closing, inherited] };

        var reach = Assert.IsType<Reach>(BaseMembers.Of(call));
        Assert.Same(closing, reach.Closing);
        Assert.Same(get, reach.Member);
        Assert.Same(inherited, Assert.Single(reach.Path!));
    }

    [Fact]
    public void AStructTestBindingIsCopiedAndAClassTestBindingCanBeHeldAsAnObject()
    {
        var r = new LocalVariable("r", slots.Closed(pair, UnknownType.Instance, UnknownType.Instance));
        var t = new LocalVariable("t", slots.Closed(tag, UnknownType.Instance));
        var declared = new LocalVariable("d", slots.Closed(tag, UnknownType.Instance));

        using(SlotBases.Enter([pair, tag], [], copied: [t], held: [r]))
        {
            Assert.True(SlotBases.Binds(r));
            Assert.True(SlotBases.Binds(t));
            Assert.False(SlotBases.Binds(declared));
            Assert.False(SlotBases.Copies(r));
            Assert.True(SlotBases.Copies(t));
            Assert.False(SlotBases.Holds(t));
            Assert.True(SlotBases.Holds(r));
        }
    }

    private Method Method(string name, params Parameter[] parameters)
    {
        return new Method(name, slots.Int, [.. parameters], new MemberModifiers { Accessibility = Accessibility.Public }) { DeclaringType = tag };
    }

    private MemberAccessExpression Reached(IMistType receiver, Field field)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(receiver, "t"), field.Name, slots.Int, member: new FieldResult(field, tag, []));
    }

    private static Field Field(string name, IMistType type, MemberType declaring, MemberModifiers modifiers = default)
    {
        return new Field(name, type, OwnershipKind.Unrestricted, modifiers with { Accessibility = Accessibility.Public }) { DeclaringType = declaring };
    }

    private AbstractType Pair()
    {
        var abstractPair = (AbstractType)HandBuiltSlots.Generic(new AbstractType("IP<,>", "Probe", new Scope(null), null, null), "A", slots.Int);
        abstractPair.TypeParametersList.Add(new TypeParameter("B", 1, abstractPair.Scope, abstractPair) { IsDependent = true, Domain = (MistType)slots.Int });
        return abstractPair;
    }

    [Fact]
    public void ATestACastAndAReadNameTheirClosing()
    {
        var closing = slots.Closed(pair, UnknownType.Instance, slots.Literal(3));
        var b = pair.TypeParametersList[1];
        var read = new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(closing, "p"), b.Name, slots.Int, member: new TypeResult(b));
        var cast = new AsExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(UnknownType.Instance, "o"), closing, AsConversionKind.Narrowing, null, closing);

        Assert.Equal([closing], SlotBases.Named(new TypeTestPattern(HandBuiltModel.Node(), closing, null)));
        Assert.Equal([closing], SlotBases.Named(cast));
        Assert.Equal(closing.FullyQualifiedName, Assert.Single(SlotBases.Named(read)).FullyQualifiedName);
        Assert.Empty(SlotBases.Named(new NewExpression(HandBuiltModel.Node(), closing, [], null, [], [])));
    }

    [Fact]
    public void APlaceTypedWithAClosingHoldingUnknownNamesItUnlessItsDeclarationIsValueRoutedOrTheClosingIsNested()
    {
        var unknown = slots.Closed(tag, UnknownType.Instance);
        var unknownValue = slots.Refinements.Built.Interner.GetOrCreateUnknownValue(slots.Int);
        var place = HandBuiltRefinements.Local(unknown, "t");

        Assert.Same(unknown, SlotBases.Placed(place));
        Assert.Null(SlotBases.Placed(HandBuiltRefinements.Local(slots.Closed(tag, slots.Literal(3)), "three")));
        Assert.Null(SlotBases.Placed(HandBuiltRefinements.Local(slots.Closed(slots.Array, unknown, unknownValue), "ts")));
        Assert.Null(SlotBases.Placed(new TypeTestPattern(HandBuiltModel.Node(), unknown, null)));

        using(SlotRoutes.Enter([tag.TypeParametersList[0]]))
        {
            Assert.Null(SlotBases.Placed(place));
        }
    }
}