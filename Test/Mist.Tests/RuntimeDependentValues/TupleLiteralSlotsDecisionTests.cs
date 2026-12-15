using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

[Trait("Tier", "1")]
public sealed class TupleLiteralSlotsDecisionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly MemberType ring;
    private readonly MemberType cell;
    private readonly LocalVariable n;

    public TupleLiteralSlotsDecisionTests()
    {
        ring = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "Capacity", slots.Int);
        cell = HandBuiltSlots.Generic(HandBuiltModel.Struct("Cell<>"), "N", slots.Int);
        n = new LocalVariable("n", slots.Refinements.Between(slots.Int, 11L, 29L, "Range"));
    }

    private TypeInterner Interner => slots.Refinements.Built.Interner;

    private NewExpression Created(MemberType definition, SlotCapture capture)
    {
        return new NewExpression(HandBuiltModel.Node(), slots.Closed(definition, capture.Value), [], null, [], []) { Captures = [capture] };
    }

    [Fact]
    public void AnElementThatDiffersFromTheExpectedOneOnlyInARunTimeSlotTakesTheExpectedElement()
    {
        var declared = slots.Closed(ring, slots.Capture(n).Value);
        var wider = slots.Closed(ring, new RefinementArgument(slots.Int, n.Type, null));

        Assert.Same(declared, TupleLiteralSlots.ElementType(Created(ring, slots.Capture(n)), declared, Interner));
        Assert.Same(wider, TupleLiteralSlots.ElementType(Created(ring, slots.Capture(n)), wider, Interner));
        Assert.Same(declared, TupleLiteralSlots.ElementType(HandBuiltRefinements.Local(slots.Closed(ring, slots.Literal(15))), declared, Interner));
    }

    [Fact]
    public void AStructElementCanForgetItsDependentValueWhenTheExpectedClosingIsUnknown()
    {
        var unknown = slots.Closed(cell, UnknownType.Instance);
        var literal = HandBuiltRefinements.Local(slots.Closed(cell, slots.Literal(15)));
        var captured = Created(cell, slots.Capture(n));

        Assert.Same(unknown, TupleLiteralSlots.ElementType(literal, unknown, Interner));
        Assert.Same(unknown, TupleLiteralSlots.ElementType(captured, unknown, Interner));
    }

    [Fact]
    public void AnElementThatOwesNoSlotProofKeepsItsOwnType()
    {
        var capture = slots.Capture(n);
        var created = Created(ring, capture);
        var text = HandBuiltRefinements.Local(slots.Refinements.String);

        Assert.Same(created.Type, TupleLiteralSlots.ElementType(created, null, Interner));
        Assert.Same(created.Type, TupleLiteralSlots.ElementType(created, slots.Closed(ring, capture.Value), Interner));
        Assert.Same(created.Type, TupleLiteralSlots.ElementType(created, UnknownType.Instance, Interner));
        Assert.Same(created.Type, TupleLiteralSlots.ElementType(created, slots.Closed(cell, capture.Value), Interner));
        Assert.Same(text.Type, TupleLiteralSlots.ElementType(text, slots.Int, Interner));
    }

    private TupleLiteralExpression Literal(params Expression[] elements)
    {
        return new TupleLiteralExpression(HandBuiltModel.Node(), elements, [.. elements.Select(_ => (string?)null)], Interner.GetOrCreateTupleType([.. elements.Select(element => element.Type)]));
    }

    [Fact]
    public void ANestedLiteralIsTypedByTheExpectedElementAtEveryDepthWhereItDiffersOnlyInARunTimeSlot()
    {
        var declared = Interner.GetOrCreateTupleType([slots.Closed(ring, slots.Capture(n).Value), slots.Int]);
        var inner = Literal(Created(ring, slots.Capture(n)), slots.Refinements.Literal(1L));
        var middle = Literal(inner, slots.Refinements.Literal(2L));
        var twice = Interner.GetOrCreateTupleType([declared, slots.Int]);

        var entered = Assert.IsType<TupleLiteralExpression>(TupleLiteralSlots.Entering(inner, declared, Interner));
        Assert.Same(declared, entered.Type);
        Assert.Equal(inner.Elements, entered.Elements);
        Assert.Same(declared, Assert.IsType<TupleLiteralExpression>(TupleLiteralSlots.Entering(inner, Interner.GetOrCreateUnionType([declared, slots.Refinements.String]), Interner)).Type);

        var deeper = Assert.IsType<TupleLiteralExpression>(TupleLiteralSlots.Entering(middle, twice, Interner));
        Assert.Same(twice, deeper.Type);
        Assert.Same(declared, deeper.Elements[0].Type);
    }

    [Fact]
    public void ALiteralThatOwesNoSlotProofAndATupleValueAreLeftAsTheyAre()
    {
        var created = Created(ring, slots.Capture(n));
        var declared = Interner.GetOrCreateTupleType([slots.Closed(ring, slots.Capture(n).Value), slots.Int]);
        var numbers = Literal(slots.Refinements.Literal(1L), slots.Refinements.Literal(2L));
        var value = HandBuiltRefinements.Local(Interner.GetOrCreateTupleType([created.Type, slots.Int]));
        var inner = Literal(created, slots.Refinements.Literal(1L));

        Assert.Same(numbers, TupleLiteralSlots.Entering(numbers, Interner.GetOrCreateTupleType([slots.Refinements.String, slots.Int]), Interner));
        Assert.Same(value, TupleLiteralSlots.Entering(value, declared, Interner));
        Assert.Same(value.Type, TupleLiteralSlots.ElementType(value, declared, Interner));
        Assert.Same(inner, TupleLiteralSlots.Entering(inner, null, Interner));
        Assert.Same(inner, TupleLiteralSlots.Entering(inner, Interner.GetOrCreateTupleType([slots.Closed(ring, slots.Capture(n).Value), slots.Int, slots.Int]), Interner));
        Assert.Same(inner, TupleLiteralSlots.Entering(inner, Interner.GetOrCreateUnionType([declared, Interner.GetOrCreateTupleType([slots.Int, slots.Int])]), Interner));
    }

    [Fact]
    public void TheExpectedElementsAreTheTargetTuplesOrThoseOfTheOneTupleOfTheLiteralsArityInAUnion()
    {
        var pair = Interner.GetOrCreateTupleType([slots.Closed(ring, slots.Capture(n).Value), slots.Int]);
        var other = Interner.GetOrCreateTupleType([slots.Refinements.String, slots.Int]);
        var triple = Interner.GetOrCreateTupleType([slots.Int, slots.Int, slots.Int]);

        Assert.Same(pair.ElementTypes, TupleLiteralSlots.Expected(pair, 2, Interner));
        Assert.Same(pair.ElementTypes, TupleLiteralSlots.Expected(Interner.GetOrCreateUnionType([pair, triple, slots.Refinements.String]), 2, Interner));
        Assert.Null(TupleLiteralSlots.Expected(pair, 3, Interner));
        Assert.Null(TupleLiteralSlots.Expected(Interner.GetOrCreateUnionType([pair, other]), 2, Interner));
        Assert.Null(TupleLiteralSlots.Expected(null, 2, Interner));
    }
}