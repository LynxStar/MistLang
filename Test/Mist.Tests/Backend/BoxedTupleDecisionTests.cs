using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// Which tuple reads <see cref="BoxedTuples"/> copies and how: a tuple holding a struct closing the nominal base answers,
/// as an element or in a nested tuple, is rebuilt with each such struct copied, and such a struct read out of a tuple is
/// a copy (runtime-dependent-values design, <em>Two routes</em>), over hand-built declarations.
/// </summary>
[Trait("Tier", "1")]
public sealed class BoxedTupleDecisionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly StructType tag;
    private readonly ClassType ring;
    private readonly ConstructedType unknownTag;
    private readonly ConstructedType unknownRing;

    public BoxedTupleDecisionTests()
    {
        tag = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Tag<>"), "N", slots.Int);
        ring = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("R<>"), "N", slots.Int);
        unknownTag = slots.Closed(tag, UnknownType.Instance);
        unknownRing = slots.Closed(ring, UnknownType.Instance);
    }

    [Fact]
    public void ATupleHoldsABoxWhereAnAnsweredStructClosingIsAnElementOrInANestedTuple()
    {
        using var bases = SlotBases.Enter([tag, ring], []);

        Assert.True(BoxedTuples.Holds(new TupleType([unknownTag, slots.Int])));
        Assert.True(BoxedTuples.Holds(new TupleType([new TupleType([slots.Int, unknownTag]), slots.Int])));
        Assert.True(BoxedTuples.Holds(new NamedTupleType(new TupleType([unknownTag, slots.Int]), ["tag", "n"])));
        Assert.False(BoxedTuples.Holds(new TupleType([unknownRing, slots.Int])));
        Assert.False(BoxedTuples.Holds(new TupleType([slots.Closed(tag, slots.Literal(4)), slots.Int])));
        Assert.False(BoxedTuples.Holds(unknownTag));
    }

    [Fact]
    public void NoTupleHoldsABoxWhereTheStructHasNoBase()
    {
        using var bases = SlotBases.Enter([], []);

        Assert.False(BoxedTuples.Holds(new TupleType([unknownTag, slots.Int])));
    }

    [Fact]
    public void AForeachBindingCopiesOnlyWhenItBindsABoxedStructOrATupleHoldingOne()
    {
        var pair = new TupleType([unknownTag, slots.Int]);
        var nested = new TupleType([slots.Int, pair]);
        var literal = slots.Closed(tag, slots.Literal(4));
        using var bases = SlotBases.Enter([tag, ring], []);

        Assert.True(BoxedTuples.CopiesBinding(new LocalVariable("tag", unknownTag)));
        Assert.True(BoxedTuples.CopiesBinding(new LocalVariable("pair", pair)));
        Assert.True(BoxedTuples.CopiesBinding(new LocalVariable("nested", nested)));
        Assert.False(BoxedTuples.CopiesBinding(new LocalVariable("tag", literal)));
        Assert.False(BoxedTuples.CopiesBinding(new LocalVariable("ring", unknownRing)));
        Assert.False(BoxedTuples.CopiesBinding(new LocalVariable("pair", new TupleType([unknownRing, slots.Int]))));
        Assert.False(BoxedTuples.CopiesBinding(new LocalVariable("_", unknownTag) { IsDiscard = true }));
        Assert.False(BoxedTuples.CopiesBinding(new LocalVariable("_", pair) { IsDiscard = true }));
    }

    [Fact]
    public void AForeachCopyPreservesDefaultSlotsInStructAndNestedTupleBindings()
    {
        var pair = new TupleType([unknownTag, slots.Int]);
        var nested = new TupleType([pair, unknownTag]);
        using var bases = SlotBases.Enter([tag], []);

        Assert.Equal("(t?.ǀCopy)!", BoxedTuples.Copy(unknownTag, "t", null, preserveDefault: true));
        Assert.Equal("(((n.Item1.Item1?.ǀCopy)!, n.Item1.Item2), (n.Item2?.ǀCopy)!)", BoxedTuples.Copy(nested, "n", null, preserveDefault: true));
    }

    [Fact]
    public void APlaceHoldingSuchATupleAndSuchAStructReadOutOfATupleAreCopiedAndAStructLocalIsLeftToItsOwnCopy()
    {
        var pair = new TupleType([unknownTag, slots.Int]);
        var nested = new TupleType([pair, slots.Int]);
        var p = HandBuiltRefinements.Local(pair, "p");
        var n = HandBuiltRefinements.Local(nested, "n");
        var shared = HandBuiltRefinements.Local(new TupleType([unknownRing, slots.Int]), "s");
        using var bases = SlotBases.Enter([tag, ring], []);

        Assert.Same(pair, BoxedTuples.Copied(p));
        Assert.Same(pair, BoxedTuples.Copied(new IndexExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(slots.Closed(slots.Array, pair, slots.Literal(1)), "a"), HandBuiltModel.Literal(slots.Int, 0), pair)));
        Assert.Same(unknownTag, BoxedTuples.Copied(Element(p, 0)));
        Assert.Same(pair, BoxedTuples.Copied(Element(n, 0)));
        Assert.Null(BoxedTuples.Copied(Element(p, 1)));
        Assert.Null(BoxedTuples.Copied(shared));
        Assert.Null(BoxedTuples.Copied(Element(shared, 0)));
        Assert.Null(BoxedTuples.Copied(HandBuiltRefinements.Local(unknownTag, "t")));
    }

    [Fact]
    public void ALocalsTupleIsRebuiltFromItsElementsAndAnyOtherIsBoundOnceFirst()
    {
        var pair = new TupleType([unknownTag, slots.Int]);
        var nested = new TupleType([pair, slots.Closed(tag, slots.Literal(3))]);
        using var bases = SlotBases.Enter([tag], []);

        Assert.Equal("(p.Item1.ǀCopy, p.Item2)", BoxedTuples.Copy(pair, "p", null));
        Assert.Equal("((n.Item1.Item1.ǀCopy, n.Item1.Item2), n.Item2)", BoxedTuples.Copy(nested, "n", null));
        Assert.Equal("(a[0] switch { var ǀt7 => (ǀt7.Item1.ǀCopy, ǀt7.Item2) })", BoxedTuples.Copy(pair, "a[0]", "ǀt7"));
        Assert.Equal("p.Item1.ǀCopy", BoxedTuples.Copy(unknownTag, "p.Item1", "ǀt3"));
    }

    [Fact]
    public void AnElementPastTheSeventhIsCopiedWhereTheValueTupleNestsIt()
    {
        var wide = new TupleType([.. Enumerable.Repeat(slots.Int, 8), unknownTag]);
        using var bases = SlotBases.Enter([tag], []);

        Assert.Equal("(w.Item1, w.Item2, w.Item3, w.Item4, w.Item5, w.Item6, w.Item7, w.Rest.Item1, w.Rest.Item2.ǀCopy)", BoxedTuples.Copy(wide, "w", null));
    }

    private static MemberAccessExpression Element(LocalReferenceExpression tuple, int position)
    {
        var type = (TupleType)tuple.Type;
        return new MemberAccessExpression(
            HandBuiltModel.Node(), tuple, $"Item{position + 1}", type.ElementTypes[position], member: new FieldResult(type.PositionalFields[position], type, []));
    }
}