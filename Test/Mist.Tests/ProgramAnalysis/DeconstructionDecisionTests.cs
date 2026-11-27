using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class DeconstructionDecisionTests
{
    private readonly OwnedSlotFragments f = new();

    [Theory]
    [InlineData("deconstruction initializer", true)]
    [InlineData("literal nested in a deconstruction initializer", false)]
    [InlineData("assignment target", true)]
    [InlineData("assignment value at a tuple target", true)]
    [InlineData("assignment value nested where the target is a local", false)]
    [InlineData("declaration initializer", false)]
    public void ALiteralIsSplitOnlyWhereATargetTakesItApart(string site, bool split)
    {
        var pair = Tuple(f.Engine, f.Int32);
        var nested = Tuple(pair, f.Int32);
        var e = Local("e", f.Engine, OwnershipKind.Owned);
        var x = Local("x", f.Engine);
        var n = Local("n", f.Int32);
        var t = Local("t", pair);
        var inner = Literal(pair, Ref(e), One());
        Statement statement = site switch
        {
            "deconstruction initializer" => new TupleDeconstructionStatement([x, n], inner),
            "literal nested in a deconstruction initializer" => new TupleDeconstructionStatement([t, n], Literal(nested, inner, One())),
            "assignment target" => Run(Assign(inner, Literal(pair, New(f.Engine), One()))),
            "assignment value at a tuple target" => Run(Assign(Literal(nested, Literal(pair, Ref(x), Ref(n)), Ref(n)), Literal(nested, inner, One()))),
            "assignment value nested where the target is a local" => Run(Assign(Literal(nested, Ref(t), Ref(n)), Literal(nested, inner, One()))),
            _ => Declare(t, inner),
        };

        Assert.Equal(split, Deconstructions.IsSplit(inner, OwnershipAnalyzer.Parents(HandBuiltModel.Block(statement))));
    }

    [Fact]
    public void ADeconstructionSplitsEachNonLiteralTupleItTakesApartOnce()
    {
        var pairType = Tuple(f.Engine, f.Int32);
        var nested = Tuple(pairType, f.Int32);
        var pair = Local("pair", pairType);
        var x = Local("x", f.Engine);
        var n = Local("n", f.Int32);
        var whole = Ref(pair);
        var atPath = Ref(pair);

        Assert.Equal([whole], Deconstructions.Splits(Assign(Literal(pairType, Ref(x), Ref(n)), whole)));
        Assert.Equal([atPath], Deconstructions.Splits(Assign(Literal(nested, Literal(pairType, Ref(x), Ref(n)), Ref(n)), Literal(nested, atPath, One()))));
        Assert.Empty(Deconstructions.Splits(Assign(Literal(pairType, Ref(x), Ref(n)), Literal(pairType, New(f.Engine), One()))));
        Assert.Empty(Deconstructions.Splits(Assign(Ref(x), New(f.Engine))));
        Assert.Equal([whole], Deconstructions.Splits(new TupleDeconstructionStatement([x, n], whole)));
        Assert.Empty(Deconstructions.Splits(new TupleDeconstructionStatement([x, n], Literal(pairType, New(f.Engine), One()))));
    }

    [Theory]
    [InlineData(OwnershipKind.Owned, false, true)]
    [InlineData(OwnershipKind.Borrowed, false, false)]
    [InlineData(OwnershipKind.Frozen, false, false)]
    [InlineData(OwnershipKind.Unrestricted, true, true)]
    public void ASpreadIsConsumedOnlyByASlotThatKeepsWhatItIsGiven(OwnershipKind tier, bool foreign, bool consumed)
    {
        var operand = Ref(Local("pair", Tuple(f.Engine, f.Int32)));
        var first = new Parameter("e", f.Engine, new ParameterModifier(false, false, tier));
        var second = new Parameter("n", f.Int32);
        var taken = foreign ? first.Modifier with { Ownership = OwnershipKind.Owned } : first.Modifier;
        var pairs = new List<CallArgument>
        {
            new(new MemberAccessExpression(HandBuiltModel.Node(90), operand, "Item1", f.Engine), first, taken),
            new(new MemberAccessExpression(HandBuiltModel.Node(90), operand, "Item2", f.Int32), second, second.Modifier),
        };

        var spread = Assert.Single(Deconstructions.Spreads(pairs));

        Assert.Same(operand, spread.Operand);
        Assert.Equal(consumed, Deconstructions.Consumes(spread.Slots));
    }

    [Fact]
    public void TwoElementReadsWrittenOutAreNoSpread()
    {
        var pair = Local("pair", Tuple(f.Engine, f.Int32));
        var pairs = new List<CallArgument>
        {
            new(new MemberAccessExpression(HandBuiltModel.Node(90), Ref(pair), "Item1", f.Engine), new Parameter("e", f.Engine), default),
            new(new MemberAccessExpression(HandBuiltModel.Node(90), Ref(pair), "Item2", f.Int32), new Parameter("n", f.Int32), default),
        };

        Assert.Empty(Deconstructions.Spreads(pairs));
    }

    [Fact]
    public void ARefusedLeafMovesNothing()
    {
        var e = Local("e", f.Engine, OwnershipKind.Owned);
        var g = Local("g", f.Engine, OwnershipKind.Owned);
        var refusedLeaf = Ref(e);
        var selection = new CoalesceExpression(HandBuiltModel.Node(), refusedLeaf, Ref(g), f.Engine);

        Assert.Equal([Place.Of(g)], OwnershipFlow.MovedSources(selection, new HashSet<Expression>(ReferenceEqualityComparer.Instance) { refusedLeaf }));
        Assert.Equal([Place.Of(e), Place.Of(g)], OwnershipFlow.MovedSources(selection, new HashSet<Expression>()));
    }

    [Theory]
    [InlineData("Copied", "Write", true, true)]
    [InlineData("Copied", "Write", false, false)]
    [InlineData("Copied", "Borrow", false, true)]
    [InlineData("Copied", "Move", false, true)]
    [InlineData("Copied", "Read", true, false)]
    [InlineData("ReadonlyRef", "Write", true, false)]
    public void ACopiedLeaseIsAReadonlyViewWhoseLenderIsNeverRebound(string kind, string action, bool self, bool forbidden)
    {
        Assert.Equal(forbidden, OwnershipFlow.Forbids(Enum.Parse<OwnershipFlow.Lease>(kind), Enum.Parse<OwnershipFlow.Action>(action), self));
    }

    private LiteralExpression One()
    {
        return HandBuiltModel.Literal(f.Int32, 1L);
    }
}