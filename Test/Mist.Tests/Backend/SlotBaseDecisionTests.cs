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

/// <summary>
/// Which closings <see cref="SlotBases"/> answers through a declaration's nominal base, when the base needs its
/// getters, when a test counts an abstract's fitting closings and which types answer that count, whose
/// binding is a copy, and which fields the base answers by reference (runtime-dependent-values design, <em>Two routes</em>, Requirements 9.7 and 11.6), over
/// hand-built declarations.
/// </summary>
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
    public void OnlyAStructsBindingIsACopy()
    {
        Assert.True(SlotBases.IsCopied(slots.Closed(tag, UnknownType.Instance)));
        Assert.False(SlotBases.IsCopied(slots.Closed(pair, UnknownType.Instance, UnknownType.Instance)));
        Assert.False(SlotBases.IsCopied(slots.Closed(sized, UnknownType.Instance)));
    }

    [Fact]
    public void OnlyAnOwnWritableInstanceFieldWhoseTypeNamesNoDependentSlotIsLentThroughTheBase()
    {
        var readonlyTag = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Fixed<>"), "N", slots.Int);
        readonlyTag.Modifiers = new MemberModifiers { IsReadonly = true };

        Assert.True(SlotBases.Lendable(tag, Field("Id", slots.Int, tag)));
        Assert.True(SlotBases.Lendable(pair, Field("Id", slots.Int, pair)));
        Assert.False(SlotBases.Lendable(tag, Field("Shared", slots.Int, tag, new MemberModifiers { IsStatic = true })));
        Assert.False(SlotBases.Lendable(tag, Field("Kept", slots.Int, tag, new MemberModifiers { IsReadonly = true })));
        Assert.False(SlotBases.Lendable(tag, Field("Slot", tag.TypeParametersList[0], tag)));
        Assert.False(SlotBases.Lendable(tag, Field("Elsewhere", slots.Int, pair)));
        Assert.False(SlotBases.Lendable(readonlyTag, Field("Id", slots.Int, readonlyTag)));
    }

    [Fact]
    public void AFieldIsLentThroughTheBaseOnlyWhereItWasReachedAndItsReceiversClosingIsAnswered()
    {
        var id = Field("Id", slots.Int, tag);
        var other = Field("Other", slots.Int, tag);
        tag.FieldsList.AddRange([id, other]);
        var unknown = slots.Closed(tag, UnknownType.Instance);
        using(SlotBases.Enter([tag], [], located: [id]))
        {
            Assert.Same(id, SlotBases.Locates(Reached(unknown, id)));
            Assert.Null(SlotBases.Locates(Reached(unknown, other)));
            Assert.Null(SlotBases.Locates(Reached(slots.Closed(tag, slots.Literal(3)), id)));
            Assert.Equal([id], SlotBases.Located(tag));
        }

        using(SlotBases.Enter([], [], located: [id]))
        {
            Assert.Null(SlotBases.Locates(Reached(unknown, id)));
            Assert.Empty(SlotBases.Located(tag));
        }
    }

    [Fact]
    public void EveryTestBindingIsBoundAndACopiedOneIsToo()
    {
        var r = new LocalVariable("r", slots.Closed(pair, UnknownType.Instance, UnknownType.Instance));
        var t = new LocalVariable("t", slots.Closed(tag, UnknownType.Instance));
        var declared = new LocalVariable("d", slots.Closed(tag, UnknownType.Instance));

        using(SlotBases.Enter([pair, tag], [], copied: [t], bound: [r]))
        {
            Assert.True(SlotBases.Binds(r));
            Assert.True(SlotBases.Binds(t));
            Assert.False(SlotBases.Binds(declared));
            Assert.False(SlotBases.Copies(r));
        }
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
}