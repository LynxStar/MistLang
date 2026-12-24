using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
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

    [Fact]
    public void AStoredTupleEntersASlotWhereEachRefinedElementConvertsToItsPosition()
    {
        var stored = Tuple(small, h.String);
        var nothing = h.Built.Type("Void");

        Assert.Null(Entering(stored, Tuple(h.Int, h.String)));
        Assert.Null(Entering(stored, Tuple(wide, h.String)));
        Assert.Null(Entering(stored, Tuple(Union(big, wide), h.String)));
        Assert.Null(Entering(stored, Union(Tuple(h.Int, h.String), nothing)));
        Assert.Null(Entering(Union(stored, nothing), Union(Tuple(Union(small, wide), h.String), nothing)));
        Assert.Null(Entering(Tuple(stored, h.Int), Tuple(Tuple(h.Int, h.String), wide)));

        Assert.Equal("MIST0157", Entering(stored, Tuple(big, h.String)));
        Assert.Equal("MIST0157", Entering(stored, Tuple(h.Int, h.Int)));
        Assert.Equal("MIST0157", Entering(Tuple(h.Int, h.String), stored));
        Assert.Equal("MIST0157", Entering(Union(stored, nothing), Tuple(h.Int, h.String)));
    }

    [Fact]
    public void AStoredTupleIsRefusedWhereAnyElementEntersNoSingleConstituent()
    {
        var stored = Tuple(small, h.String);
        var single = h.Built.Type("Single");
        var fixedPoint = h.Built.Type("Decimal");
        var real = Union(single, fixedPoint);
        var tiny = h.Refine(h.Built.Type("Byte"), ComparisonKind.LessThan, 10L, "Tiny");

        Assert.Equal("MIST0157", Entering(stored, Tuple(real, h.String)));
        Assert.Equal("MIST0157", Entering(stored, Tuple(Union(big, single, fixedPoint), h.String)));
        Assert.Equal("MIST0157", Entering(stored, Union(Tuple(real, h.String), h.Built.Type("Void"))));
        Assert.Equal("MIST0157", Entering(Tuple(stored, h.Int), Tuple(Tuple(real, h.String), h.Int)));
        Assert.Equal("MIST0157", Entering(Tuple(small, h.Int), Tuple(h.Int, real)));
        Assert.Equal("MIST0157", Entering(Tuple(tiny, h.String), Tuple(Union(h.Built.Type("Int16"), h.Built.Type("UInt16")), h.String)));

        Assert.Null(Entering(stored, Tuple(Union(h.Int, single, fixedPoint), h.String)));
        Assert.Null(Entering(stored, Tuple(Union(single, h.Double), h.String)));
        Assert.Null(Entering(Tuple(Union(h.Int, h.String), small), Tuple(Union(h.Int, h.String, h.Bool), h.Int)));
    }

    [Fact]
    public void ACastIsRefusedWhereAnElementEntersNoSingleConstituent()
    {
        var target = Tuple(Union(h.Built.Type("Single"), h.Built.Type("Decimal")), h.String);
        var cast = new CastExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(Tuple(small, h.String)), target, [], target);

        Assert.Equal("MIST0149", CastAnalyzer.Judge(cast, h.Built.Interner, new Dictionary<CastOperator, ConversionRefusal>())?.Number.Value);
    }

    [Fact]
    public void AnArmsCommonTypeCarriesATupleThatWouldNotEnterAlone()
    {
        var single = h.Built.Type("Single");
        var slot = Tuple(Union(single, h.Built.Type("Decimal")), h.String);
        var stored = HandBuiltRefinements.Local(Tuple(small, h.String));

        Assert.True(CommonArmType.Carries(stored, Tuple(single, h.String), slot, h.Built.Interner));
        Assert.False(CommonArmType.Carries(stored, Tuple(small, h.String), slot, h.Built.Interner));
    }

    [Fact]
    public void TheConversionToABaseIsNoReasonToChooseAnOverloadOrAnOperator()
    {
        Assert.False(Converts(Tuple(small, h.String), Tuple(h.Int, h.String)));
        Assert.False(Converts(Tuple(small, h.String), Tuple(Union(big, wide), h.String)));
    }

    [Fact]
    public void AByReferenceArgumentStillNeedsTheSameTuple()
    {
        var target = new ValueTarget(null, Tuple(small, h.String), Tuple(h.Int, h.String), null, [], RequiresIdentity: true);

        Assert.Equal("MIST0157", Assignability.JudgeSlot(target, h.Built.Interner)?.Number.Value);
    }

    [Fact]
    public void ACastReachesTheTupleAnAssignmentWould()
    {
        var target = Tuple(h.Int, h.String);
        var cast = new CastExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(Tuple(small, h.String)), target, [], target);

        Assert.Null(CastAnalyzer.Judge(cast, h.Built.Interner, new Dictionary<CastOperator, ConversionRefusal>()));
    }

    private string? Entering(IMistType from, IMistType to)
    {
        return Assignability.JudgeSlot(ValueTarget.Of(HandBuiltRefinements.Local(from), to), h.Built.Interner)?.Number.Value;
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