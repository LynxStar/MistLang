using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// ownership-v3 Requirements 10.3 and 10.4 over hand-built bodies: each refused pattern is one complaint among every
/// ownership rule that walks the body, and each admitted one is none.
/// </summary>
[Trait("Tier", "2")]
public sealed class PatternOwnershipRefusalTests
{
    private readonly OwnedSlotFragments f = new();

    [Theory]
    [InlineData("a var subpattern")]
    [InlineData("a typed subpattern")]
    [InlineData("a property pattern subpattern")]
    [InlineData("a switch arm")]
    [InlineData("a lambda")]
    public void ASubpatternBindingAnOwnedMemberIsRefusedOnce(string shape)
    {
        var x = Local("x", f.Dog, OwnershipKind.Owned);
        var c = Local("c", f.Engine);
        Pattern inner = shape switch
        {
            "a typed subpattern" => new TypeTestPattern(HandBuiltModel.Node(37), f.Engine, c),
            "a property pattern subpattern" => new PropertyPattern(HandBuiltModel.Node(37), f.Engine, [], c),
            _ => new CatchAllPattern(HandBuiltModel.Node(37), f.Engine, c),
        };
        var pattern = new PropertyPattern(HandBuiltModel.Node(), f.Dog, [Collar(inner)]);
        Expression tested = shape == "a switch arm"
            ? new SwitchExpression(HandBuiltModel.Node(), Ref(x), [new SwitchArm(HandBuiltModel.Node(), pattern, null, Number(1))], f.Int32)
            : Test(Ref(x), pattern);
        Statement use = shape == "a lambda"
            ? Run(new LambdaExpression(HandBuiltModel.Node(), [], null, HandBuiltModel.Block(Declare(x, New(f.Dog)), Run(tested)), false, f.Int32))
            : Run(tested);
        var body = shape == "a lambda" ? HandBuiltModel.Block(use) : HandBuiltModel.Block(Declare(x, New(f.Dog)), use);

        var refused = Assert.Single(Ownership(body));

        Assert.Equal("MIST0591", refused.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(refused.Location).Offset);
        Assert.StartsWith("This pattern binds 'c', an owned value inside 'x'", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AMovingNamedTupleIsRefusedOnceForItsOwnedElementAlone()
    {
        var pair = Tuple(f.Int32, f.Engine);
        var x = Local("x", pair, OwnershipKind.Owned);
        var elements = new List<Pattern> { new CatchAllPattern(HandBuiltModel.Node(), f.Int32, Local("a", f.Int32)), new CatchAllPattern(HandBuiltModel.Node(37), f.Engine, Local("e", f.Engine)) };
        var moving = new TuplePattern(HandBuiltModel.Node(), elements, pair, null, Local("t", pair)) { MovesScrutinee = true };
        var body = HandBuiltModel.Block(Declare(x, Literal(pair, Number(1), New(f.Engine))), Run(Test(Ref(x), moving)));

        var refused = Assert.Single(Ownership(body));

        Assert.Equal(("MIST0591", 37), (refused.Number.Value, Assert.IsType<SourceRange>(refused.Location).Offset));
    }

    [Theory]
    [InlineData("a copyable member")]
    [InlineData("a var pattern")]
    [InlineData("a type test")]
    public void ABindingOfTheWholeValueOrACopyableMemberIsAdmitted(string shape)
    {
        var x = Local("x", f.Dog, OwnershipKind.Owned);
        Pattern pattern = shape switch
        {
            "a copyable member" => new PropertyPattern(HandBuiltModel.Node(), f.Dog,
                [new PropertySubpattern(HandBuiltModel.Node(), "Legs", new CatchAllPattern(HandBuiltModel.Node(), f.Int32, Local("v", f.Int32)), f.Int32, new FieldResult(f.Legs, f.Dog, []))]),
            "a var pattern" => new CatchAllPattern(HandBuiltModel.Node(), f.Dog, Local("y", f.Dog)),
            _ => new TypeTestPattern(HandBuiltModel.Node(), f.Dog, Local("d", f.Dog)),
        };

        Assert.Empty(Ownership(HandBuiltModel.Block(Declare(x, New(f.Dog)), Run(Test(Ref(x), pattern)))));
    }

    [Theory]
    [InlineData("a borrowed parameter", "'b' is a borrowed parameter.")]
    [InlineData("this", "'this' is the receiver, which the caller still holds.")]
    [InlineData("a selection", "is a selection that may name a value something else holds.")]
    public void AMovingPatternOverAValueTheBodyDoesNotOwnIsRefusedOnce(string source, string ending)
    {
        var b = Bound(Parameter("b", f.Engine, OwnershipKind.Borrowed));
        var first = Local("first", f.Engine, OwnershipKind.Owned);
        var second = Local("second", f.Engine, OwnershipKind.Owned);
        var (scrutinee, type) = source switch
        {
            "a borrowed parameter" => ((Expression)Ref(b), (ProgramModel.Contracts.Types.IMistType)f.Engine),
            "this" => (This(f.Rig), f.Rig),
            _ => (new CoalesceExpression(HandBuiltModel.Node(), Ref(first), Ref(second), f.Engine), f.Engine),
        };
        var moving = new TypeTestPattern(HandBuiltModel.Node(37), type, Local("t", type)) { MovesScrutinee = true };
        var member = f.Body(f.Rig, "M", ThisTier.Owned, Declare(first, New(f.Engine)), Declare(second, New(f.Engine)), Run(Test(scrutinee, moving)));

        var refused = Assert.Single(Ownership(member.Body!, member));

        Assert.Equal(("MIST0592", 37), (refused.Number.Value, Assert.IsType<SourceRange>(refused.Location).Offset));
        Assert.EndsWith(ending, refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("a field of this", "this.First")]
    [InlineData("a field of a borrowed parameter", "p.First")]
    public void AMovingPatternOverAFieldIsOneMoveOutOfIt(string source, string location)
    {
        var p = Bound(Parameter("p", f.Rig, OwnershipKind.Borrowed));
        var field = source == "a field of this" ? Access(This(f.Rig), f.First, 37) : Access(Ref(p), f.First, 37);
        var moving = new TypeTestPattern(HandBuiltModel.Node(), f.Engine, Local("e", f.Engine)) { MovesScrutinee = true };
        var member = f.Body(f.Rig, "M", ThisTier.Borrowed, Run(Test(field, moving)));

        var refused = Assert.Single(Ownership(member.Body!, member));

        Assert.Equal(("MIST0584", 37), (refused.Number.Value, Assert.IsType<SourceRange>(refused.Location).Offset));
        Assert.StartsWith($"Cannot move into a pattern '{location}'", refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("an owned local")]
    [InlineData("an owned parameter")]
    [InlineData("a temporary")]
    [InlineData("a field in its type's own Drop")]
    public void AMovingPatternOverWhatTheBodyOwnsIsAdmitted(string source)
    {
        var x = Local("x", f.Engine, OwnershipKind.Owned);
        var owned = Bound(Parameter("o", f.Engine, OwnershipKind.Owned));
        var moving = new TypeTestPattern(HandBuiltModel.Node(), f.Engine, Local("e", f.Engine)) { MovesScrutinee = true };
        Statement[] statements = source switch
        {
            "an owned local" => [Declare(x, New(f.Engine)), Run(Test(Ref(x), moving))],
            "an owned parameter" => [Run(Test(Ref(owned), moving))],
            "a temporary" => [Run(Test(New(f.Engine), moving))],
            _ => [Run(Test(Access(This(f.Rig), f.First), moving))],
        };
        var member = f.Body(f.Rig, source == "a field in its type's own Drop" ? "Drop" : "M", null, statements);

        Assert.Empty(Ownership(member.Body!, member));
    }

    [Fact]
    public void AMovingPatternOverALeaseValuedLocalIsOneFailedInference()
    {
        var b = Bound(Parameter("b", f.Ticket, OwnershipKind.Borrowed));
        var x = Local("x", f.Ticket, infers: true);
        var moving = new TypeTestPattern(HandBuiltModel.Node(), f.Ticket, Local("t", f.Ticket)) { MovesScrutinee = true };
        var body = HandBuiltModel.Block(Declare(x, Ref(b)), Run(Test(Ref(x, 37), moving)));

        var refused = Assert.Single(Ownership(body));

        Assert.Equal(("MIST0569", 37), (refused.Number.Value, Assert.IsType<SourceRange>(refused.Location).Offset));
    }

    [Theory]
    [InlineData(true, ThisTier.Owned)]
    [InlineData(false, ThisTier.None)]
    public void AMovingPatternAsksItsScrutineeLocalForOwnership(bool moves, ThisTier expected)
    {
        var x = Local("x", f.Engine, infers: true);
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), f.Engine, Local("e", f.Engine)) { MovesScrutinee = moves };
        var body = HandBuiltModel.Block(Declare(x, New(f.Engine)), Run(Test(Ref(x), pattern)));

        Assert.Equal(expected, LocalDemands.Of(body, new ThisTiers()).Required(x));
    }

    private PropertySubpattern Collar(Pattern pattern)
    {
        return new PropertySubpattern(HandBuiltModel.Node(), "Collar", pattern, f.Engine, new FieldResult(f.Collar, f.Dog, []));
    }

    private IsPatternExpression Test(Expression scrutinee, Pattern pattern)
    {
        return new IsPatternExpression(HandBuiltModel.Node(), scrutinee, pattern, f.Model.Type("Boolean"));
    }

    private LiteralExpression Number(long value)
    {
        return HandBuiltModel.Literal(f.Int32, value);
    }

    private IReadOnlyList<Diagnostic> Ownership(Block body, Method? member = null)
    {
        IProgramAnalyzer[] analyzers = [new OwnershipAnalyzer(), new SlotMoveAnalyzer(), new HandOutAnalyzer(), new PatternOwnershipAnalyzer(), new TierInferenceAnalyzer()];
        return [.. analyzers.SelectMany(analyzer => f.Model.Analyze(analyzer, body, f.Types, member is null ? null : f.Rig, member))];
    }
}