using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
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
/// An arm that yields its binding of a selection mixing a temporary with a place passes the temporary's release
/// to whatever is lent the switch's result (ownership-v3 10.6), and the place stays with its owner (10.1).
/// </summary>
public sealed class YieldedSelectionLeafTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(OwnershipKind.Borrowed, true, true)]
    [InlineData(OwnershipKind.Frozen, true, true)]
    [InlineData(OwnershipKind.Owned, true, false)]
    [InlineData(OwnershipKind.Borrowed, false, false)]
    public void ACallHoldsTheTemporaryLeafAnArmYieldsOnlyWhenItIsLentTheResult(OwnershipKind tier, bool mixed, bool held)
    {
        var (choice, fresh, source) = Yielding(f.Token, mixed);
        var call = f.Call(Touch(f.Token, tier), choice);

        var lent = LentValues.Of(call).Select(found => found.Value).ToList();

        Assert.Equal(held, lent.Contains(fresh, ReferenceEqualityComparer.Instance));
        Assert.DoesNotContain(lent, value => value is LocalReferenceExpression { Local: var local } && ReferenceEquals(local, source));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ThePlanPassesTheLeafToTheCallAndNotToTheSwitch()
    {
        var (choice, fresh, source) = Yielding(f.Token);
        var body = HandBuiltModel.Block(Declare(source, f.New(3)), Run(f.Call(Touch(f.Token), choice)));

        var plan = LocalLifetimes.Plan(body);

        Assert.Same(fresh, Assert.Single(plan.LentLeaves(choice)));
        Assert.Empty(plan.HeldLeaves(choice));
        Assert.NotEqual(LifetimeRelease.None, plan.ReleaseOf(source));
        Assert.Contains(PurityJudge.ExitDropEffects(body, member: null), exit => ReferenceEquals(exit.At, fresh.Node));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnEnclosingSwitchHoldsTheLeafAnInnerArmYields()
    {
        var (inner, fresh, source) = Yielding(f.Token);
        var outer = Reading(inner);

        var plan = LocalLifetimes.Plan(HandBuiltModel.Block(Declare(source, f.New(3)), Declare(f.Local("picked", f.Int32), outer)));

        Assert.Same(fresh, Assert.Single(plan.HeldLeaves(outer)));
        Assert.Same(fresh, Assert.Single(plan.LentLeaves(inner)));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AMovedResultLeavesTheLeafWithTheValueThatTookIt()
    {
        var (choice, _, source) = Yielding(f.Token);
        var body = HandBuiltModel.Block(Declare(source, f.New(3)), Declare(f.Local("taken", f.Token, OwnershipKind.Owned), choice));

        Assert.Empty(LocalLifetimes.Plan(body).LentLeaves(choice));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("class", "Sink.Touch(__e3)")]
    [InlineData("struct", "Sink.Touch(ref __e3)")]
    public void TheLoweringReleasesAYieldedLeafAfterTheCallAndAnyOtherAtItsArmsEnd(string shape, string touch)
    {
        var type = f.DisciplinedValue(shape, SubstructuralDiscipline.Linear);
        var (choice, _, source) = Yielding(type);

        var emitted = Emitted(HandBuiltModel.Block(Declare(source, f.Call(Make(type))), Run(f.Call(Touch(type), choice))));

        var held = emitted.IndexOf("MistOwnership.Taken(__e1 = Sink.Make(), ref __e2)", StringComparison.Ordinal);
        var unyielded = emitted.IndexOf("__e2 = false; __e1.Drop();", held + 1, StringComparison.Ordinal);
        var called = emitted.IndexOf(touch, StringComparison.Ordinal);
        var released = emitted.LastIndexOf("__e1.Drop();", StringComparison.Ordinal);
        Assert.True(held >= 0 && held < unyielded && unyielded < called && called < released, emitted);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ANestedStructSelectionDeclaresEveryTagAheadOfTheSwitchesThatSetIt()
    {
        var type = f.DisciplinedValue("struct", SubstructuralDiscipline.Linear);
        var (inner, _, source) = Yielding(type);
        var outer = Reading(f.Selected("switch", f.Call(Make(type)), inner));

        var emitted = Emitted(HandBuiltModel.Block(Declare(source, f.Call(Make(type))), Declare(f.Local("picked", f.Int32), outer)));

        var lastTag = emitted.LastIndexOf(" = 0;", emitted.IndexOf("switch (", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.True(lastTag >= 0, emitted);
        Assert.DoesNotContain("int __e", emitted[emitted.IndexOf("switch (", StringComparison.Ordinal)..].Split("int picked")[0], StringComparison.Ordinal);
    }

    private (SwitchExpression Choice, Expression Fresh, LocalVariable Source) Yielding(IMistType type, bool mixed = true)
    {
        var source = f.Local("source", type, OwnershipKind.Owned);
        var bound = f.Local("bound", type, OwnershipKind.Borrowed);
        var fresh = f.Call(Make(type));
        var choice = new SwitchExpression(HandBuiltModel.Node(), mixed ? f.Selected("switch", fresh, Ref(source)) : Ref(source),
        [
            new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), type, bound), f.Condition(), Ref(bound)),
            new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), type, null), null, Ref(source)),
        ], type);
        return (choice, fresh, source);
    }

    private SwitchExpression Reading(Expression scrutinee)
    {
        var read = f.Local("read", scrutinee.Type, OwnershipKind.Borrowed);
        return new SwitchExpression(HandBuiltModel.Node(), scrutinee,
            [new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), scrutinee.Type, read), null, f.Call(Touch(scrutinee.Type, returns: f.Int32), Ref(read)))], f.Int32);
    }

    private Method Make(IMistType type)
    {
        return new Method("Make", type, [], new MemberModifiers { IsStatic = true, IsOwned = true }) { DeclaringType = f.Sink };
    }

    private Method Touch(IMistType type, OwnershipKind tier = OwnershipKind.Borrowed, IMistType? returns = null)
    {
        return new Method("Touch", returns ?? f.Void, [new Parameter("g", type, new ParameterModifier(IsReadonly: false, IsRef: false, tier))],
            new MemberModifiers { IsStatic = true })
        { DeclaringType = f.Sink };
    }
}