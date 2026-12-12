using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

[Trait("Tier", "1")]
public sealed class TupleConstituentDecisionTests
{
    private readonly HandBuiltSlots slots = new();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AConstituentCanDifferInDependentSlotsAtAnyTupleDepth(bool nested)
    {
        var interner = slots.Refinements.Built.Interner;
        var ring = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "Capacity", slots.Int);
        var name = new LocalVariable("m", slots.Int);

        TupleType tuple(ConstructedType closing, bool matching)
        {
            var pair = interner.GetOrCreateTupleType([closing, matching ? slots.Int : slots.Refinements.String]);
            return nested ? interner.GetOrCreateTupleType([pair, slots.Refinements.String]) : pair;
        }

        var constituent = tuple(slots.Closed(ring, slots.Capture(name, slots.Int).Value), true);
        var pattern = tuple(slots.Closed(ring, slots.Capture(name, slots.Int).Value), true);
        var wrongShape = tuple(slots.Closed(ring, slots.Capture(name, slots.Int).Value), false);
        var union = Assert.IsType<UnionType>(interner.GetOrCreateUnionType([wrongShape, constituent, slots.Refinements.String]));

        Assert.Same(constituent, Assert.Single(TupleConstituents.Agreeing(union, pattern)));
        Assert.Empty(TupleConstituents.Agreeing(union, interner.GetOrCreateTupleType([pattern, slots.Int, slots.Int])));

        var five = tuple(slots.Closed(ring, slots.Literal(5)), true);
        var six = tuple(slots.Closed(ring, slots.Literal(6)), true);
        var literals = Assert.IsType<UnionType>(interner.GetOrCreateUnionType([five, slots.Refinements.String]));
        Assert.Empty(TupleConstituents.Agreeing(literals, six));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADependentTuplePatternKeepsEveryCompatibleShape(bool includesExact)
    {
        var interner = slots.Refinements.Built.Interner;
        var ring = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "Capacity", slots.Int);
        var five = slots.Closed(ring, slots.Literal(5));
        var captured = slots.Closed(ring, slots.Capture(new LocalVariable("m", slots.Int), slots.Int).Value);
        var numericSibling = interner.GetOrCreateTupleType([five, slots.Refinements.Built.Type("Int64")]);
        var compatible = interner.GetOrCreateTupleType([captured, slots.Int]);
        var tested = interner.GetOrCreateTupleType([five, slots.Int]);
        var union = Assert.IsType<UnionType>(interner.GetOrCreateUnionType(includesExact
            ? [tested, numericSibling, compatible, slots.Refinements.String]
            : [numericSibling, compatible, slots.Refinements.String]));

        var candidates = TupleConstituents.Agreeing(union, tested);
        Assert.Equal(includesExact ? [tested, compatible] : [compatible], candidates);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATupleValueEntersTheOneTupleOfItsArityThatDiffersOnlyInDependentSlots(bool nested)
    {
        var interner = slots.Refinements.Built.Interner;
        var ring = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "Capacity", slots.Int);
        var name = new LocalVariable("m", slots.Int);

        TupleType tuple(IMistType first, IMistType second)
        {
            var pair = interner.GetOrCreateTupleType([first, second]);
            return nested ? interner.GetOrCreateTupleType([pair, slots.Refinements.String]) : pair;
        }

        ConstructedType captured()
        {
            return slots.Closed(ring, slots.Capture(name, slots.Int).Value);
        }

        var value = tuple(captured(), slots.Int);
        var constituent = tuple(captured(), slots.Int);
        var union = Assert.IsType<UnionType>(interner.GetOrCreateUnionType([constituent, slots.Refinements.String]));

        Assert.Same(constituent, TupleConstituents.Entered(union, value));
        Assert.Equal(ConversionKind.Implicit, ConversionClassifier.Classify(value, union, interner));
        Assert.Equal(ConversionKind.None, ConversionClassifier.Classify(value, constituent, interner));

        Assert.Null(TupleConstituents.Entered(union, tuple(captured(), slots.Refinements.String)));
        Assert.Null(TupleConstituents.Entered(union, interner.GetOrCreateTupleType([value, slots.Int, slots.Int])));
        Assert.Null(TupleConstituents.Entered(union, slots.Int));

        var sibling = tuple(captured(), slots.Int);
        var ambiguous = Assert.IsType<UnionType>(interner.GetOrCreateUnionType([constituent, sibling, slots.Refinements.String]));
        Assert.Null(TupleConstituents.Entered(ambiguous, value));
        Assert.Equal(ConversionKind.None, ConversionClassifier.Classify(value, ambiguous, interner));

        var five = Assert.IsType<UnionType>(interner.GetOrCreateUnionType([tuple(slots.Closed(ring, slots.Literal(5)), slots.Int), slots.Refinements.String]));
        Assert.Null(TupleConstituents.Entered(five, tuple(slots.Closed(ring, slots.Literal(6)), slots.Int)));
        Assert.NotNull(TupleConstituents.Entered(five, value));
    }
}