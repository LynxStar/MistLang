using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// A scrutinee selected from a temporary or a place has the temporary's release points on the path that
/// made it (ownership-v3 10.6), and the place stays with its owner (10.1).
/// </summary>
public sealed class MixedSelectionLeafTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("fresh-and-local", "plain", 1)]
    [InlineData("fresh-and-local", "discard", 1)]
    [InlineData("coalesced", "plain", 1)]
    [InlineData("nested", "plain", 2)]
    [InlineData("all-fresh", "plain", 0)]
    [InlineData("all-local", "plain", 0)]
    [InlineData("fresh-and-local", "moving", 0)]
    [InlineData("fresh-and-local", "yielding", 0)]
    [InlineData("fresh-and-local", "viewing", 0)]
    [InlineData("fresh-and-local", "computing", 1)]
    public void ASwitchHoldsOnlyTheTemporaryLeavesOfAMixedSelection(string selection, string arm, int held)
    {
        var (choice, fresh, _, _) = Selecting(selection, arm);
        var bindings = new PatternBindings(new FlowGraphs(), _ => true, type => ReferenceEquals(type, f.Token), _ => null);

        var leaves = bindings.HeldLeaves(choice);

        Assert.True(fresh.Take(held).SequenceEqual(leaves, ReferenceEqualityComparer.Instance));
        Assert.Equal(selection == "all-fresh", bindings.HoldsSelectedScrutinee(choice));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("fresh-and-local", "plain")]
    [InlineData("coalesced", "discard")]
    [InlineData("fresh-and-local", "computing")]
    public void ThePlanHoldsTheTemporaryLeafAndLeavesTheLocalWithItsOwner(string selection, string arm)
    {
        var (choice, fresh, local, body) = Selecting(selection, arm);

        var plan = LocalLifetimes.Plan(new FlowGraphs(), body);

        Assert.Same(fresh[0], Assert.Single(plan.HeldLeaves(choice)));
        Assert.False(plan.HoldsScrutinee(choice));
        Assert.Empty(plan.Handoffs);
        Assert.NotEqual(LifetimeRelease.None, plan.ReleaseOf(local));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void TheLoweringReleasesTheTemporaryLeafOnlyOnThePathThatMadeIt()
    {
        var (_, _, _, body) = Selecting("fresh-and-local", "discard");

        var emitted = Emitted(body);

        var held = emitted.IndexOf("MistOwnership.Taken(__e2 = new Token(1), ref __e3)", StringComparison.Ordinal);
        var exit = emitted.IndexOf("finally", held, StringComparison.Ordinal);
        var released = emitted.IndexOf("if (__e3)", exit, StringComparison.Ordinal);
        Assert.True(held >= 0 && exit > held && released > exit, emitted);
        Assert.Equal(emitted.IndexOf("__e2.Drop();", StringComparison.Ordinal), emitted.LastIndexOf("__e2.Drop();", StringComparison.Ordinal));
        Assert.DoesNotContain("= source, ref", emitted, StringComparison.Ordinal);
        Assert.Equal(emitted.IndexOf("source.Drop();", StringComparison.Ordinal), emitted.LastIndexOf("source.Drop();", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AFailedGuardOfABindingArmReleasesTheLeafBeforeADiscardArmRuns()
    {
        var (_, _, _, body) = Selecting("fresh-and-local", "plain");

        var emitted = Emitted(body);

        var failed = emitted.IndexOf("__e3 = false; __e2.Drop();", StringComparison.Ordinal);
        var left = emitted.IndexOf("break;", failed, StringComparison.Ordinal);
        var fallback = emitted.IndexOf("switch (true)", StringComparison.Ordinal);
        Assert.True(failed >= 0 && failed < left && left < fallback, emitted);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void TheHeldLeafsDropIsAnExitDropEffect()
    {
        var (_, fresh, _, body) = Selecting("fresh-and-local", "plain");

        var exits = PurityJudge.ExitDropEffects(new FlowGraphs(), body, member: null).ToList();

        var exit = Assert.Single(exits, exit => exit.Name == "matched temporary");
        Assert.Same(fresh[0].Node, exit.At);
    }

    private (SwitchExpression Choice, List<Expression> Fresh, LocalVariable Local, Block Body) Selecting(string selection, string arm)
    {
        var local = f.Local("source", f.Token, OwnershipKind.Owned);
        var maybe = new Method("Maybe", f.Optional(f.Token), [], new MemberModifiers { IsStatic = true, IsOwned = true }) { DeclaringType = f.Sink };
        List<Expression> fresh = selection switch
        {
            "all-local" => [],
            "coalesced" => [f.Call(maybe)],
            "fresh-and-local" => [f.New(1)],
            _ => [f.New(1), f.New(2)],
        };
        var scrutinee = selection switch
        {
            "all-local" => f.Selected("switch", Ref(local), Ref(local)),
            "all-fresh" => f.Selected("switch", fresh[0], fresh[1]),
            "coalesced" => new CoalesceExpression(HandBuiltModel.Node(), fresh[0], Ref(local), f.Token),
            "nested" => f.Selected("switch", fresh[0], f.Selected("switch", fresh[1], Ref(local))),
            _ => f.Selected("switch", fresh[0], Ref(local)),
        };
        var binding = f.Local("bound");
        Pattern first = arm == "discard"
            ? new CatchAllPattern(HandBuiltModel.Node(), f.Token, null)
            : new TypeTestPattern(HandBuiltModel.Node(), f.Token, binding) { MovesScrutinee = arm == "moving" };
        var read = new Parameter("t", f.Token, new ParameterModifier(IsReadonly: false, IsRef: false, OwnershipKind.Borrowed));
        var remake = new Method("Remake", f.Token, [read], new MemberModifiers { IsStatic = true, IsOwned = arm == "computing" })
        {
            DeclaringType = f.Sink,
            ReturnOwnership = arm == "computing" ? OwnershipKind.Owned : OwnershipKind.Borrowed,
            ReturnedLoanParameter = arm == "computing" ? null : 0,
        };
        Expression result = arm switch
        {
            "yielding" => Ref(binding),
            "viewing" or "computing" => f.Call(remake, Ref(binding)),
            _ => HandBuiltModel.Literal(f.Int32, 1),
        };
        Expression fallback = ReferenceEquals(result.Type, f.Token) ? Ref(local) : HandBuiltModel.Literal(f.Int32, 2);
        var choice = new SwitchExpression(HandBuiltModel.Node(), scrutinee,
        [
            new SwitchArm(HandBuiltModel.Node(), first, f.Condition(), result),
            new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Token, null), null, fallback),
        ], result.Type);
        Statement use = ReferenceEquals(result.Type, f.Token) ? Run(f.Call(f.Lend, choice)) : Declare(f.Local("picked", f.Int32), choice);
        return (choice, fresh, local, HandBuiltModel.Block(Declare(local, f.New(3)), use));
    }
}