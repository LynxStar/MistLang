using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class TupleRefinementConversionTests
{
    private readonly HandBuiltRefinements h = new();
    private readonly RefinedType small;
    private readonly RefinedType big;
    private readonly IMistType wide;

    public TupleRefinementConversionTests()
    {
        small = h.Refine(h.Int, ComparisonKind.LessThan, 10L, "Small");
        big = h.Refine(h.Int, ComparisonKind.GreaterThan, 100L, "Big");
        wide = h.Built.Type("Int64");
    }

    [Fact]
    public void ATupleOfARefinementConvertsWhereItsSlotIsAUnionHoldingThatRefinement()
    {
        var stored = Tuple(small, h.String);

        Assert.True(Converts(stored, Tuple(Union(small, wide), h.String)));
        Assert.True(Converts(stored, Tuple(Union(small, h.String), h.String)));
        Assert.True(Converts(stored, Tuple(Union(small, big), h.String)));
        Assert.True(Converts(Tuple(stored, h.Int), Tuple(Tuple(Union(small, wide), h.String), wide)));
        Assert.False(Converts(stored, Tuple(Union(big, h.String), h.String)));
        Assert.False(Converts(stored, Tuple(Union(small, wide), h.Int)));
        Assert.False(Converts(stored, Tuple(Union(small, wide), h.String, h.Int)));
    }

    [Fact]
    public void AUnionTakesSuchATupleOnlyWhereNoOtherOfItsTuplesCould()
    {
        var stored = Tuple(small, h.String);
        var holding = Tuple(Union(small, wide), h.String);

        Assert.True(Converts(stored, Union(holding, wide)));
        Assert.True(Converts(stored, Union(holding, Tuple(h.String, h.String))));
        Assert.False(Converts(stored, Union(holding, Tuple(Union(small, h.String), h.String))));
        Assert.False(Converts(stored, Union(Tuple(Union(small, h.String), h.String), Tuple(h.Int, h.String))));
    }

    [Fact]
    public void ALiteralStillRecordsTheTupleOfAUnionItEntersThatWay()
    {
        var holding = Tuple(Union(small, wide), h.String);
        var literal = new TupleLiteralExpression(
            HandBuiltModel.Node(), [HandBuiltRefinements.Local(small, "s"), h.Literal("a")], [null, null], Tuple(small, h.String));

        var entered = Assert.IsType<TupleLiteralExpression>(ImplicitConversions.At(literal, Union(holding, h.Built.Type("Void")), h.Built.Interner));

        Assert.Same(holding, entered.UnionEntry?.Constituent);
    }

    private bool Converts(IMistType from, IMistType to)
    {
        var free = ConversionClassifier.IsFree(from, to, h.Built.Interner);
        Assert.Equal(free, ConversionClassifier.IsImplicit(from, to, h.Built.Interner));
        return free;
    }

    private IMistType Tuple(params IMistType[] elements)
    {
        return h.Built.Interner.GetOrCreateTupleType(elements);
    }

    private IMistType Union(params IMistType[] constituents)
    {
        return h.Built.Interner.GetOrCreateUnionType(constituents);
    }
}