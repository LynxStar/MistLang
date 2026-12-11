using Mist.ProgramModel.Construction.Binding;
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

        Assert.Same(constituent, TupleConstituents.Agreeing(union, pattern));
        Assert.Null(TupleConstituents.Agreeing(union, interner.GetOrCreateTupleType([pattern, slots.Int, slots.Int])));

        var five = tuple(slots.Closed(ring, slots.Literal(5)), true);
        var six = tuple(slots.Closed(ring, slots.Literal(6)), true);
        var literals = Assert.IsType<UnionType>(interner.GetOrCreateUnionType([five, slots.Refinements.String]));
        Assert.Null(TupleConstituents.Agreeing(literals, six));
    }
}