using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// ownership-v3 Requirements 4.4 and 10.5 over hand-built bodies: a tuple literal that is built moves each owned value
/// it holds, one taken apart where it is written moves through its targets, and a tuple taken apart otherwise is
/// consumed whole. A place moves once per statement.
/// </summary>
[Trait("Tier", "2")]
public sealed class OwnedTupleFlowTests
{
    private readonly OwnedSlotFragments f = new();

    [Theory]
    [InlineData("declaration")]
    [InlineData("owned argument")]
    [InlineData("borrowed argument")]
    public void ATupleLiteralMovesTheOwnedValueItHolds(string destination)
    {
        var e = Local("e", f.Engine, OwnershipKind.Owned);
        var pair = Tuple(f.Engine, f.Int32);
        var literal = Literal(pair, Ref(e), One());
        Statement built = destination switch
        {
            "declaration" => Declare(new LocalVariable("t", pair) { InfersOwnership = true }, literal),
            "owned argument" => Run(Pass(Static("Hold", f.Void, Declared("t", pair, OwnershipKind.Owned)), literal)),
            _ => Run(Pass(Static("Look", f.Void, Declared("t", pair, OwnershipKind.Borrowed)), literal)),
        };

        var found = Analyze(Declare(e, New(f.Engine)), built, Run(Pass(Keep(), Ref(e, 37))));

        Assert.Equal(["MIST0227"], found.Select(diagnostic => diagnostic.Number.Value));
        Assert.Equal(37, Assert.IsType<SourceRange>(found[0].Location).Offset);
    }

    [Theory]
    [InlineData("a lease", true)]
    [InlineData("a clone of a lease", false)]
    [InlineData("a construction", false)]
    public void AnOwnedTupleElementMustBeOwned(string element, bool refused)
    {
        var b = Bound(Declared("b", f.Engine, OwnershipKind.Borrowed));
        f.Engine.MethodsList.Add(new Method("Clone", f.Engine, [], DeclarationFragments.Public with { IsOwned = true }) { DeclaringType = f.Engine });
        Expression value = element switch
        {
            "a lease" => Ref(b, 37),
            "a clone of a lease" => new CloneExpression(HandBuiltModel.Node(37), Ref(b)),
            _ => New(f.Engine),
        };

        var found = Analyze(Declare(new LocalVariable("t", Tuple(f.Engine, f.Int32)) { InfersOwnership = true }, Literal(Tuple(f.Engine, f.Int32), value, One())));

        Assert.Equal(refused ? ["MIST0264"] : [], found.Select(diagnostic => diagnostic.Number.Value));
        Assert.True(!refused || found[0].Message.Contains("an owned tuple", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("a built tuple")]
    [InlineData("a deconstruction declaration")]
    [InlineData("a deconstructing assignment")]
    public void TwoMovesOfOnePlaceInOneStatementAreOneUseAfterMove(string statement)
    {
        var e = Local("e", f.Engine, OwnershipKind.Owned);
        var both = Tuple(f.Engine, f.Engine);
        var x = Local("x", f.Engine, OwnershipKind.Owned);
        var y = Local("y", f.Engine, OwnershipKind.Owned);
        Statement[] moving = statement switch
        {
            "a built tuple" => [Run(Pass(Static("Hold", f.Void, Declared("t", both, OwnershipKind.Owned)), Literal(both, Ref(e), Ref(e, 37))))],
            "a deconstruction declaration" => [new TupleDeconstructionStatement([x, y], Literal(both, Ref(e), Ref(e, 37)))],
            _ => [Declare(x, New(f.Engine)), Declare(y, New(f.Engine)), Run(Assign(Literal(both, Ref(x), Ref(y)), Literal(both, Ref(e), Ref(e, 37))))],
        };

        var found = Analyze([Declare(e, New(f.Engine)), .. moving]);

        Assert.Equal(["MIST0227"], found.Select(diagnostic => diagnostic.Number.Value));
        Assert.Equal(37, Assert.IsType<SourceRange>(found[0].Location).Offset);
    }

    [Fact]
    public void ADeconstructingSwapLeavesBothLive()
    {
        var a = Local("a", f.Engine, OwnershipKind.Owned);
        var b = Local("b", f.Engine, OwnershipKind.Owned);
        var both = Tuple(f.Engine, f.Engine);
        var keep = Keep();

        Assert.Empty(Analyze(
            Declare(a, New(f.Engine)), Declare(b, New(f.Engine)), Run(Assign(Literal(both, Ref(a), Ref(b)), Literal(both, Ref(b), Ref(a)))),
            Run(Pass(keep, Ref(a))), Run(Pass(keep, Ref(b)))));
    }

    [Theory]
    [InlineData("declaration")]
    [InlineData("assignment")]
    public void ADeconstructionConsumesATupleItTakesApartOnce(string form)
    {
        var pairType = Tuple(f.Engine, f.Int32);
        var pair = Local("pair", pairType, OwnershipKind.Owned);
        var x = Local("x", f.Engine, OwnershipKind.Owned);
        var n = Local("n", f.Int32);
        Statement[] split = form == "declaration"
            ? [new TupleDeconstructionStatement([x, n], Ref(pair))]
            : [Declare(x, New(f.Engine)), Declare(n, One()), Run(Assign(Literal(pairType, Ref(x), Ref(n)), Ref(pair)))];

        var found = Analyze([Declare(pair, Literal(pairType, New(f.Engine), One())), .. split, Run(Pass(Static("Hold", f.Void, Declared("t", pairType, OwnershipKind.Owned)), Ref(pair, 37)))]);

        Assert.Equal(["MIST0227"], found.Select(diagnostic => diagnostic.Number.Value));
        Assert.Contains("'pair'", found[0].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ALeaseCannotBeTakenApart()
    {
        var pairType = Tuple(f.Engine, f.Int32);
        var pair = Bound(Declared("pair", pairType, OwnershipKind.Borrowed));

        var found = Analyze(new TupleDeconstructionStatement([Local("x", f.Engine), Local("n", f.Int32)], Ref(pair, 37)));

        Assert.Equal(["MIST0264"], found.Select(diagnostic => diagnostic.Number.Value));
        Assert.Contains("the deconstruction that takes it apart", found[0].Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(OwnershipKind.Owned, true)]
    [InlineData(OwnershipKind.Borrowed, false)]
    [InlineData(OwnershipKind.Frozen, false)]
    public void ASpreadConsumesItsTupleOnlyWhereASlotKeepsWhatItIsGiven(OwnershipKind slot, bool consumed)
    {
        var pairType = Tuple(f.Engine, f.Int32);
        var pair = Local("pair", pairType, OwnershipKind.Owned);
        var take = Static("Take", f.Void, Declared("e", f.Engine, slot), Declared("n", f.Int32, OwnershipKind.Unrestricted));
        var first = Ref(pair);
        var second = Ref(pair);

        var found = Analyze(
            Declare(pair, Literal(pairType, New(f.Engine), One())),
            Run(Pass(take, Spread(first, 1, f.Engine), Spread(first, 2, f.Int32))),
            Run(Pass(take, Spread(second, 1, f.Engine), Spread(second, 2, f.Int32))));

        Assert.Equal(consumed ? ["MIST0227"] : [], found.Select(diagnostic => diagnostic.Number.Value));
    }

    [Theory]
    [InlineData("a tuple literal", true)]
    [InlineData("a split tuple literal", false)]
    [InlineData("a literal a written declaration refuses", false)]
    public void ATupleHoldingALinearValueIsRefusedWhereItWouldExist(string site, bool reported)
    {
        var ticketed = Tuple(f.Int32, f.Ticket);
        var literal = Literal(ticketed, One(), New(f.Ticket));
        Statement statement = site switch
        {
            "a tuple literal" => Declare(new LocalVariable("t", ticketed) { InfersOwnership = true }, literal),
            "a split tuple literal" => new TupleDeconstructionStatement([Local("n", f.Int32), Local("t", f.Ticket)], literal),
            _ => new ReturnStatement(literal, ticketed),
        };

        var found = f.Model.Analyze(new TupleDisciplineAnalyzer(), HandBuiltModel.Block(statement));

        Assert.Equal(reported ? ["MIST0567"] : [], found.Select(diagnostic => diagnostic.Number.Value));
    }

    [Theory]
    [InlineData("parameter", "parameter 't'")]
    [InlineData("result", "the result of 'Make'")]
    public void ADeclarationWritingATupleWithALinearMemberIsRefused(string site, string holder)
    {
        var ticketed = Tuple(f.Int32, f.Ticket);
        var declared = site == "parameter"
            ? new Method("Make", f.Void, [Declared("t", ticketed, OwnershipKind.Owned)], DeclarationFragments.Public) { DeclaringType = f.Engine, DeclarationNode = HandBuiltModel.Node(37) }
            : new Method("Make", ticketed, [], DeclarationFragments.Public with { IsOwned = true }) { DeclaringType = f.Engine, DeclarationNode = HandBuiltModel.Node(37) };
        f.Engine.MethodsList.Add(declared);

        var diagnostic = Assert.Single(f.Model.Analyze(new TupleDisciplineAnalyzer(), types: [f.Engine]));

        Assert.Equal("MIST0567", diagnostic.Number.Value);
        Assert.Contains($"linear value in {holder} of tuple type", diagnostic.Message, StringComparison.Ordinal);
    }

    private IReadOnlyList<Diagnostic> Analyze(params Statement[] statements)
    {
        return f.Model.Analyze(new OwnershipAnalyzer(), HandBuiltModel.Block(statements));
    }

    private Method Keep()
    {
        return Static("Keep", f.Void, Declared("e", f.Engine, OwnershipKind.Owned));
    }

    private LiteralExpression One()
    {
        return HandBuiltModel.Literal(f.Int32, 1L);
    }

    private static MemberAccessExpression Spread(Expression operand, int item, IMistType type)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(90), operand, $"Item{item}", type);
    }

    private static InvocationExpression Pass(Method method, params Expression[] arguments)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), arguments, method.ReturnType, method,
            [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }

    private static Parameter Declared(string name, IMistType type, OwnershipKind ownership)
    {
        return new Parameter(name, type, new ParameterModifier(false, false, ownership)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(37) };
    }
}