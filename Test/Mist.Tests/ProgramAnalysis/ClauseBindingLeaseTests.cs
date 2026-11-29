using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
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
/// ownership-v3 Requirement 13.4 for a member's context-clause binding and the copies made of a context binding: a clause
/// binding of an owned value is a borrowed lease of what its caller's with scope installed, and a local copied from any context
/// binding is a lease of it, cloned only where a use needs ownership.
/// </summary>
[Trait("Tier", "2")]
public sealed class ClauseBindingLeaseTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly Method keep;
    private readonly Method look;

    public ClauseBindingLeaseTests()
    {
        f.Engine.MethodsList.Add(new Method("Clone", f.Engine, [], DeclarationFragments.Public with { IsOwned = true }) { DeclaringType = f.Engine });
        keep = Static("Keep", f.Void, Tiered("e", OwnershipKind.Owned, f.Engine));
        look = Static("Look", f.Void, Tiered("e", OwnershipKind.Frozen, f.Engine));
    }

    [Theory]
    [InlineData("a plain owned class", ThisTier.Borrowed)]
    [InlineData("a linear class", ThisTier.Borrowed)]
    [InlineData("an ordinary class", ThisTier.None)]
    public void AClauseBindingOfAnOwnedValueIsABorrowedLeaseOfTheInstalledValue(string kind, ThisTier tier)
    {
        var ctx = Clause(kind switch
        {
            "a plain owned class" => f.Engine,
            "a linear class" => f.Ticket,
            _ => HandBuiltModel.Class("Plain"),
        });

        Assert.Equal(tier, LocalOwnership.For(HandBuiltModel.Block()).Of(ctx));
        Assert.Equal(kind != "an ordinary class", LocalOwnership.IsClauseLease(ctx));
    }

    [Fact]
    public void AWithBlockBindingIsAnOwnedLocalOfItsContextAndNoClauseLease()
    {
        var c = new LocalVariable("c", f.Engine) { IsContextBound = true };
        var body = HandBuiltModel.Block(new WithBlockStatement(New(f.Engine), HandBuiltModel.Block(), c));

        Assert.Equal(ThisTier.Owned, LocalOwnership.For(body).Of(c));
        Assert.False(LocalOwnership.IsClauseLease(c));
    }

    [Theory]
    [InlineData("calls a member that changes it")]
    [InlineData("lends it frozen")]
    [InlineData("lends it borrowed")]
    public void AClauseBindingIsLentAsTheBorrowedLeaseItIs(string use)
    {
        var ctx = Clause(f.Engine);
        var tune = Static("Tune", f.Void, Tiered("e", OwnershipKind.Borrowed, f.Engine));
        Expression used = use switch
        {
            "calls a member that changes it" => CallOn(Ref(ctx), f.Rev),
            "lends it frozen" => Pass(look, Ref(ctx)),
            _ => Pass(tune, Ref(ctx)),
        };

        Assert.Empty(Diagnose(HandBuiltModel.Block(Run(used))));
    }

    [Fact]
    public void AClauseBindingIsReachedAsABorrowedRootAndCapturedAsABorrowedLease()
    {
        var ctx = Clause(f.Engine);

        Assert.Equal(RootTier.Borrowed, RootTiers.Of(ctx, LocalOwnership.For(HandBuiltModel.Block()), new ThisTiers()));
        Assert.Equal("borrowed", EscapeAnalyzer.Why(ctx).Kind);
    }

    [Theory]
    [InlineData("a clause binding", "changes it")]
    [InlineData("a clause binding", "reads it")]
    [InlineData("a clause binding", "hands it to an owner")]
    [InlineData("a with-block binding", "changes it")]
    [InlineData("a with-block binding", "reads it")]
    [InlineData("a with-block binding", "hands it to an owner")]
    public void ALocalCopiedFromAContextBindingIsALeaseClonedOnlyWhereAUseNeedsOwnership(string source, string use)
    {
        var clause = source == "a clause binding";
        var c = clause ? Clause(f.Engine) : new LocalVariable("c", f.Engine) { IsContextBound = true };
        var x = Local("x", f.Engine, infers: true);
        var copy = new CloneExpression(HandBuiltModel.Node(), Ref(c)) { PendingInto = x, PendingFrom = c };
        var handed = new CloneExpression(HandBuiltModel.Node(), Ref(x)) { PendingFrom = x };
        Statement used = use switch
        {
            "changes it" => Run(CallOn(Ref(x), f.Rev)),
            "reads it" => Run(Pass(look, Ref(x))),
            _ => Run(Pass(keep, handed)),
        };
        Statement[] uses = [Declare(x, copy), used];
        var body = clause ? HandBuiltModel.Block(uses) : HandBuiltModel.Block(new WithBlockStatement(New(f.Engine), HandBuiltModel.Block(uses), c));
        FlowGraphs.Shared.Register(body);

        var locals = LocalOwnership.For(body);
        Assert.True(locals.IsLoan(x));
        Assert.True(LocalOwnership.IsElided(copy));
        Assert.True(use != "hands it to an owner" || locals.Applies(handed));
        Assert.Empty(Diagnose(body));
    }

    [Theory]
    [InlineData("drops it", "MIST0479")]
    [InlineData("drops a copy of it", "MIST0479")]
    [InlineData("drops a lease copy of it", "MIST0479")]
    [InlineData("drops an owned value of its own", null)]
    public void AClauseBindingIsNeverDroppedByTheMemberItIsLentTo(string use, string? expected)
    {
        var drop = new Method("Drop", f.Void, [], DeclarationFragments.Public) { DeclaringType = f.Engine };
        f.Engine.MethodsList.Add(drop);
        var ctx = Clause(f.Engine);
        var x = Local("x", f.Engine, infers: true);
        var own = Local("own", f.Engine, OwnershipKind.Owned);
        Statement[] statements = use switch
        {
            "drops it" => [Run(CallOn(Ref(ctx), drop))],
            "drops a copy of it" => [Declare(x, Ref(ctx)), Run(CallOn(Ref(x), drop))],
            "drops a lease copy of it" => [Declare(x, new CloneExpression(HandBuiltModel.Node(), Ref(ctx)) { PendingInto = x, PendingFrom = ctx }), Run(CallOn(Ref(x), drop))],
            _ => [Declare(own, New(f.Engine)), Run(CallOn(Ref(own), drop))],
        };
        var body = HandBuiltModel.Block(statements);
        FlowGraphs.Shared.Register(body);

        Assert.Equal(expected is null ? [] : [expected], Diagnose(body).Select(diagnostic => diagnostic.Number.Value));
    }

    [Theory]
    [InlineData("returns it as owned", "MIST0479 MIST0263")]
    [InlineData("returns a clone of it as owned", null)]
    public void AClauseBindingIsNeverReturnedAsAnOwner(string use, string? expected)
    {
        var ctx = Clause(f.Engine);
        Expression returned = use == "returns it as owned" ? Ref(ctx) : new CloneExpression(HandBuiltModel.Node(), Ref(ctx));
        var member = new Method("Give", f.Engine, [], DeclarationFragments.Public with { IsStatic = true, IsOwned = true })
        {
            DeclaringType = f.Counter,
            Body = HandBuiltModel.Block(new ReturnStatement(returned, f.Engine)),
        };

        Assert.Equal(expected is null ? [] : expected.Split(' '), f.Model.Analyze(new OwnershipAnalyzer(), member.Body!, owner: f.Counter, member: member).Select(diagnostic => diagnostic.Number.Value));
    }

    [Theory]
    [InlineData("lends the slot of a field of it", null)]
    [InlineData("swaps a field of it with an owned local", null)]
    [InlineData("lends its own slot", "MIST0479")]
    [InlineData("swaps it with an owned local", "MIST0479")]
    public void AClauseBindingIsTheInstalledValueOnlyAsAWhole(string use, string? expected)
    {
        var ctx = Clause(f.Rig);
        var spare = Local("spare", f.Engine, OwnershipKind.Owned);
        var other = Local("other", f.Rig, OwnershipKind.Owned);
        var turn = Static("Turn", f.Void, Parameter("e", f.Engine, OwnershipKind.Borrowed, isRef: true));
        var replace = Static("Replace", f.Void, Parameter("r", f.Rig, OwnershipKind.Borrowed, isRef: true));
        Statement[] statements = use switch
        {
            "lends the slot of a field of it" => [Run(Pass(turn, Access(Ref(ctx), f.First, 37)))],
            "swaps a field of it with an owned local" => [Declare(spare, New(f.Engine)), Run(new SwapExpression(HandBuiltModel.Node(), Access(Ref(ctx), f.First, 37), Ref(spare), f.Engine))],
            "lends its own slot" => [Run(Pass(replace, Ref(ctx, 37)))],
            _ => [Declare(other, New(f.Rig)), Run(new SwapExpression(HandBuiltModel.Node(), Ref(ctx, 37), Ref(other), f.Rig))],
        };
        var body = HandBuiltModel.Block(statements);
        FlowGraphs.Shared.Register(body);

        Assert.Equal(expected is null ? [] : [expected], f.Model.Analyze(new OwnershipAnalyzer(), body).Select(diagnostic => diagnostic.Number.Value));
    }

    [Theory]
    [InlineData("passes it owned after an inner with over it", "MIST0479 MIST0264")]
    [InlineData("swaps it after an inner with over it", "MIST0479")]
    [InlineData("lends its own slot after an inner with over it", "MIST0479")]
    [InlineData("replaces a field of it inside an inner with over it", null)]
    [InlineData("lends the slot of a field of it after an inner with over it", null)]
    public void AClauseBindingStaysTheInstalledValueAfterAnInnerWithOverIt(string use, string? expected)
    {
        var ctx = Clause(f.Rig);
        var other = Local("other", f.Rig, OwnershipKind.Owned);
        var eat = Static("Eat", f.Void, Tiered("r", OwnershipKind.Owned, f.Rig));
        var turn = Static("Turn", f.Void, Parameter("e", f.Engine, OwnershipKind.Borrowed, isRef: true));
        var replace = Static("Replace", f.Void, Parameter("r", f.Rig, OwnershipKind.Borrowed, isRef: true));
        Statement[] inner = use == "replaces a field of it inside an inner with over it" ? [Run(Assign(Access(Ref(ctx), f.First, 37), New(f.Engine)))] : [];
        Statement[] after = use switch
        {
            "passes it owned after an inner with over it" => [Run(Pass(eat, Ref(ctx, 37)))],
            "swaps it after an inner with over it" => [Declare(other, New(f.Rig)), Run(new SwapExpression(HandBuiltModel.Node(), Ref(ctx, 37), Ref(other), f.Rig))],
            "lends its own slot after an inner with over it" => [Run(Pass(replace, Ref(ctx, 37)))],
            "lends the slot of a field of it after an inner with over it" => [Run(Pass(turn, Access(Ref(ctx), f.First, 37)))],
            _ => [],
        };
        var body = HandBuiltModel.Block([new WithBlockStatement(Ref(ctx), HandBuiltModel.Block(inner)), .. after]);
        FlowGraphs.Shared.Register(body);

        Assert.Equal(expected is null ? [] : expected.Split(' '), f.Model.Analyze(new OwnershipAnalyzer(), body).Select(diagnostic => diagnostic.Number.Value));
    }

    [Theory]
    [InlineData(SubstructuralDiscipline.Linear, "MIST0264")]
    [InlineData(SubstructuralDiscipline.None, null)]
    public void AClauseBindingOfAStructLentByLocationIsNeverCopiedIntoAnOwnedLocal(SubstructuralDiscipline discipline, string? expected)
    {
        var seat = HandBuiltModel.Struct("Seat");
        seat.Modifiers = new MemberModifiers { Discipline = discipline, IsOwned = discipline == SubstructuralDiscipline.None };
        seat.FieldsList.Add(new Field("E", f.Engine, OwnershipKind.Owned, default) { DeclaringType = seat });
        var ctx = Clause(seat);
        var d = Local("d", seat, infers: true);
        var body = HandBuiltModel.Block(Declare(d, Ref(ctx, 37)), Run(Assign(Ref(d), New(seat))));
        FlowGraphs.Shared.Register(body);

        Assert.Equal(expected is null ? [] : [expected], f.Model.Analyze(new OwnershipAnalyzer(), body).Select(diagnostic => diagnostic.Number.Value).Distinct());
    }

    private IReadOnlyList<Diagnostic> Diagnose(Block body)
    {
        return [.. f.Model.Analyze(new OwnershipAnalyzer(), body), .. f.Model.Analyze(new TierAnalyzer(), body), .. f.Model.Analyze(new TierInferenceAnalyzer(), body)];
    }

    private static LocalVariable Clause(IMistType type)
    {
        return new LocalVariable("ctx", type) { IsContextBound = true, IsClauseBound = true };
    }

    private static Parameter Tiered(string name, OwnershipKind ownership, IMistType type)
    {
        return new Parameter(name, type, new ParameterModifier(false, false, ownership)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(37) };
    }

    private static InvocationExpression Pass(Method method, params Expression[] arguments)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), arguments, method.ReturnType, method,
            [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }
}