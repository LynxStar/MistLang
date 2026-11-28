using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// Over hand-built bodies, the readers of ended values agree: the statement holds an unused replace result, the lifetime plan
/// records an overwritten location that is no home and leaves a home to its flow, exit analysis sees the drop each ending
/// runs, and a fact about a field is forgotten across a store whose ended value's <c>Drop</c> may write.
/// </summary>
public sealed class EndedValueLifetimeTests
{
    private readonly LifetimeFragments f = new();

    [Fact]
    [Trait("Tier", "2")]
    public void AStatementHoldsAnUnusedReplaceResultAndATestedOne()
    {
        var c = f.Local("c");
        var discarded = Replace(Ref(c), f.New(7));
        var tested = Replace(Ref(c), f.New(8));
        var test = f.Is(tested, f.Local("t"));

        Assert.Contains(discarded, LentValues.Once(Run(discarded)));
        Assert.Same(tested, Assert.Single(LentValues.CarriersOf(test)));
        Assert.DoesNotContain(tested, LentValues.Once(Run(f.Call(f.Take, tested))));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ThePlanEndsAnOverwrittenFieldWithoutAFlagAndLeavesAHomeToItsFlow()
    {
        var store = Store(f.First, f.New(2));
        var set = new Method("Set", f.Void, [], default) { DeclaringType = f.Holder, Body = HandBuiltModel.Block(Run(store)) };
        var refill = Store(f.First, f.New(3));
        var drop = f.HolderDrop(HandBuiltModel.Block(Run(DropOf(Ref(f.First))), Run(refill)));

        var plan = LocalLifetimes.Plan(set.Body!, set, f.Holder);

        Assert.Equal(EndGuard.Null, plan.Overwrite(store));
        Assert.Equal<(object?, LifetimeRelease)?>((null, LifetimeRelease.AtExit), plan.Replaced(store));
        Assert.Null(LocalLifetimes.Plan(drop.Body!, drop, f.Holder).Overwrite(refill));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ExitAnalysisSeesTheDropEachEndingRuns()
    {
        var c = f.Local("c");
        var replace = Replace(Ref(c), f.New(7));
        var store = Store(f.First, f.New(2));
        var set = new Method("Set", f.Void, [], default) { DeclaringType = f.Holder, Body = HandBuiltModel.Block(Run(store)) };

        Assert.Contains(PurityJudge.ExitDrops(HandBuiltModel.Block(Declare(c, f.New(4)), Run(replace)), null), drop => ReferenceEquals(drop.At, replace.Node));
        Assert.Contains(PurityJudge.ExitDrops(set.Body!, set), drop => ReferenceEquals(drop.At, store.Target.Node));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AStoreForgetsFieldFactsOnlyWhenTheValueItEndsMayWrite()
    {
        var keeping = HandBuiltModel.Class("Keeping");
        keeping.Modifiers = f.Token.Modifiers;
        keeping.MethodsList.Add(new Method("Drop", f.Void, [], new MemberModifiers { IsReadonly = true }) { DeclaringType = keeping });
        var kept = new Field("Kept", keeping, ProgramModel.Model.Enums.OwnershipKind.Unrestricted, default) { DeclaringType = f.Holder };
        var effects = new FieldEffects();

        Assert.True(effects.MayWrite(Store(f.First, f.New(2))));
        Assert.False(effects.MayWrite(Store(kept, new NewExpression(HandBuiltModel.Node(), keeping, [], null, [], []))));
        Assert.False(effects.MayWrite(Assign(f.Local("n", f.Int32), HandBuiltModel.Literal(f.Int32, 1))));
    }

    private static ReplaceExpression Replace(Expression slot, Expression value)
    {
        return new ReplaceExpression(HandBuiltModel.Node(), slot, value, slot.Type);
    }
}