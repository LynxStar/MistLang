using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// An arm's own owning binding yielded as the arm's result is a temporary with a temporary's release
/// points (ownership-v3 10.6), and a temporary lent to a call ends after the call (21.9).
/// </summary>
public sealed class YieldedArmOwnerTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("owned-arm", "borrowed", true)]
    [InlineData("owned-arm", "frozen", true)]
    [InlineData("temporary-scrutinee", "borrowed", true)]
    [InlineData("held-selection", "borrowed", true)]
    [InlineData("property-arm", "borrowed", true)]
    [InlineData("property-arm", "frozen", true)]
    [InlineData("typed-property-arm", "borrowed", true)]
    [InlineData("property-arm-of-selection", "borrowed", true)]
    [InlineData("property-arm-of-place", "borrowed", false)]
    [InlineData("mixed-selection", "borrowed", false)]
    [InlineData("plain-arm", "borrowed", false)]
    [InlineData("owned-arm", "owned", false)]
    public void ACallHoldsAnArmsOwningBindingItIsLent(string arm, string tier, bool held)
    {
        var (call, yielded, _, _) = Lending(f.Token, arm, tier);

        Assert.Equal(held, LentValues.Of(new FlowGraphs(), call).Any(lent => ReferenceEquals(lent.Value, yielded)));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("class", "owned-arm", true)]
    [InlineData("struct", "owned-arm", true)]
    [InlineData("class", "temporary-scrutinee", true)]
    [InlineData("class", "held-selection", true)]
    [InlineData("struct", "held-selection", true)]
    [InlineData("class", "owned-arm-keeping", false)]
    public void AYieldedBindingHandsItsReleaseToTheCall(string shape, string arm, bool handed)
    {
        var (_, _, binding, body) = Lending(f.DisciplinedValue(shape, SubstructuralDiscipline.Linear), arm, "borrowed");

        Assert.Equal(handed, LocalLifetimes.Plan(new FlowGraphs(), body).ReleaseOf(binding) is LifetimeRelease.None);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("class", "MistOwnership.Taken(__e2 = selected, ref __e3)")]
    [InlineData("struct", "ref MistOwnership.Lent(ref __e2, selected, ref __e3)")]
    public void TheLoweringReleasesAYieldedBindingOnceAfterTheCall(string shape, string hold)
    {
        var (_, _, _, body) = Lending(f.DisciplinedValue(shape, SubstructuralDiscipline.Linear), "owned-arm", "borrowed");

        var emitted = Emitted(body);

        Assert.DoesNotContain("selected.Drop()", emitted, StringComparison.Ordinal);
        var held = emitted.IndexOf(hold, StringComparison.Ordinal);
        var called = emitted.IndexOf("Sink.Touch(", StringComparison.Ordinal);
        var released = emitted.IndexOf("__e2.Drop();", StringComparison.Ordinal);
        Assert.True(held >= 0 && held < called && called < released, emitted);
        Assert.Equal(released, emitted.LastIndexOf("__e2.Drop();", StringComparison.Ordinal));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("class", "MistOwnership.Taken(__e1 = selected, ref __e2)")]
    [InlineData("struct", "ref MistOwnership.Lent(ref __e1, selected, ref __e2)")]
    public void TheLoweringReleasesABindingOfAHeldSelectionOnceAfterTheCall(string shape, string hold)
    {
        var (_, _, _, body) = Lending(f.DisciplinedValue(shape, SubstructuralDiscipline.Linear), "held-selection", "borrowed");

        var emitted = Emitted(body);

        Assert.DoesNotContain("selected.Drop()", emitted, StringComparison.Ordinal);
        var held = emitted.IndexOf(hold, StringComparison.Ordinal);
        var called = emitted.IndexOf("Sink.Touch(", StringComparison.Ordinal);
        var released = emitted.IndexOf("__e1.Drop();", StringComparison.Ordinal);
        Assert.True(held >= 0 && held < called && called < released, emitted);
        Assert.Equal(released, emitted.LastIndexOf("__e1.Drop();", StringComparison.Ordinal));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("class", "MistOwnership.Taken(__e1 = selected, ref __e2)")]
    [InlineData("struct", "ref MistOwnership.Lent(ref __e1, selected, ref __e2)")]
    public void TheLoweringReleasesABindingOfAPropertyPatternOnceAfterTheCall(string shape, string hold)
    {
        var (_, _, _, body) = Lending(f.DisciplinedValue(shape, SubstructuralDiscipline.Linear), "property-arm", "borrowed");

        var emitted = Emitted(body);

        Assert.DoesNotContain("selected.Drop()", emitted, StringComparison.Ordinal);
        var held = emitted.IndexOf(hold, StringComparison.Ordinal);
        var called = emitted.IndexOf("Sink.Touch(", StringComparison.Ordinal);
        var released = emitted.IndexOf("__e1.Drop();", StringComparison.Ordinal);
        Assert.True(held >= 0 && held < called && called < released, emitted);
        Assert.Equal(released, emitted.LastIndexOf("__e1.Drop();", StringComparison.Ordinal));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("switch")]
    [InlineData("coalesce")]
    public void ASelectionOfAStructNestedInAnotherAssignsTheEnclosingReference(string enclosing)
    {
        var (_, _, _, body) = Lending(f.DisciplinedValue("struct", SubstructuralDiscipline.Linear), "owned-arm", "borrowed", enclosing: enclosing);

        var emitted = Emitted(body);

        var declared = emitted.IndexOf("scoped ref Value __e4 = ", StringComparison.Ordinal);
        Assert.True(declared >= 0, emitted);
        Assert.Equal(declared, emitted.LastIndexOf("scoped ref", StringComparison.Ordinal));
        Assert.Contains("__e4 = ref MistOwnership.Lent(ref __e2, selected, ref __e3);", emitted, StringComparison.Ordinal);
        Assert.Contains("__e4 = ref fallback;", emitted, StringComparison.Ordinal);
        Assert.Contains("Sink.Touch(ref __e4);", emitted, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnAwaitInALaterArgumentReselectsTheHeldStructByTag()
    {
        var (_, _, _, body) = Lending(f.DisciplinedValue("struct", SubstructuralDiscipline.Linear), "owned-arm", "borrowed", awaited: true);

        var emitted = Emitted(body);

        Assert.DoesNotContain("scoped ref", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("selected.Drop()", emitted, StringComparison.Ordinal);
        var held = emitted.IndexOf("MistOwnership.Taken(__e2 = selected, ref __e3)", StringComparison.Ordinal);
        var awaitedAt = emitted.IndexOf("await pending", StringComparison.Ordinal);
        var called = emitted.IndexOf("Sink.Touch(ref (__e4 == 0 ? ref __e2 : ref fallback), ", StringComparison.Ordinal);
        var released = emitted.IndexOf("__e2.Drop();", StringComparison.Ordinal);
        Assert.True(held >= 0 && held < awaitedAt && awaitedAt < called && called < released, emitted);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true, OwnershipKind.Borrowed)]
    [InlineData(false, OwnershipKind.Borrowed)]
    [InlineData(true, OwnershipKind.Owned)]
    [InlineData(false, OwnershipKind.Owned)]
    public void AnArmOwnsWhatItNamesByATypeThatInheritsItsDrop(bool moves, OwnershipKind tier)
    {
        var (call, arm, yielded) = Derived(moves, tier);

        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block([Run(call)]));

        Assert.NotNull(plan.Taken(arm));
        Assert.Equal(LifetimeRelease.None, plan.ReleaseOf(yielded.Local));
        Assert.Equal(tier == OwnershipKind.Borrowed, LentValues.Of(new FlowGraphs(), call).Any(lent => ReferenceEquals(lent.Value, yielded)));
        Assert.Equal(tier == OwnershipKind.Owned, plan.HoldsOperand(yielded));
        Assert.True(PatternBindings.BindsScrutinee(new FlowGraphs(), arm));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true)]
    [InlineData(false)]
    public void TheLoweringReleasesAYieldedBindingThatInheritsItsDropOnceAfterTheCall(bool moves)
    {
        var emitted = Emitted(HandBuiltModel.Block([Run(Derived(moves, OwnershipKind.Borrowed).Call)]));

        var held = emitted.IndexOf("MistOwnership.Taken(__e1 = derived, ref __e2)", StringComparison.Ordinal);
        var called = emitted.IndexOf("Sink.Touch(", StringComparison.Ordinal);
        var released = emitted.IndexOf("__e1.Drop();", StringComparison.Ordinal);
        Assert.True(held >= 0 && held < called && called < released, emitted);
        Assert.Equal(released, emitted.LastIndexOf("__e1.Drop();", StringComparison.Ordinal));
        Assert.DoesNotContain("derived.Drop()", emitted, StringComparison.Ordinal);
    }

    private (InvocationExpression Call, SwitchArm Arm, LocalReferenceExpression Yielded) Derived(bool moves, OwnershipKind tier)
    {
        var derived = f.Inheriting(isStruct: false);
        var parent = ((ConcreteType)derived).BaseType!;
        var make = new Method("Make", parent, [], new MemberModifiers { IsStatic = true, IsOwned = true }) { DeclaringType = f.Sink };
        var yielded = Ref(f.Local("derived", derived, moves ? OwnershipKind.Owned : OwnershipKind.Unrestricted));
        var other = f.Local("other", parent);
        var arm = new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), derived, yielded.Local) { MovesScrutinee = moves },
            null, new ImplicitConversionExpression(HandBuiltModel.Node(), yielded, parent, []));
        var choice = new SwitchExpression(HandBuiltModel.Node(), f.Call(make),
            [arm, new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), parent, other), null, Ref(other))], parent);
        var touch = new Method("Touch", f.Void, [Owned("g", parent, tier), new Parameter("n", f.Int32)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        return (f.Call(touch, choice, f.Call(f.Risky)), arm, yielded);
    }

    private (InvocationExpression Call, Expression Yielded, LocalVariable Binding, Block Body) Lending(
        IMistType type, string arm, string tier, bool awaited = false, string? enclosing = null)
    {
        var maybe = f.Local("maybe", f.Optional(type), OwnershipKind.Owned);
        var fallback = f.Local("fallback", type, OwnershipKind.Owned);
        var binding = f.Local("selected", type, arm == "plain-arm" ? OwnershipKind.Unrestricted : OwnershipKind.Owned);
        var make = new Method("Maybe", f.Optional(type), [], new MemberModifiers { IsStatic = true, IsOwned = true }) { DeclaringType = f.Sink };
        var scrutinee = arm switch
        {
            "temporary-scrutinee" or "property-arm" or "typed-property-arm" => f.Call(make),
            "held-selection" or "property-arm-of-selection" => f.Selected("switch", Fresh(type), Fresh(type)),
            "mixed-selection" => f.Selected("switch", Fresh(type), Ref(fallback)),
            _ => Ref(maybe),
        };
        Pattern pattern = arm.Contains("property-arm", StringComparison.Ordinal)
            ? new PropertyPattern(HandBuiltModel.Node(), type, [], binding, arm.StartsWith("typed", StringComparison.Ordinal) ? new TypeTestPattern(HandBuiltModel.Node(), type, null) : null)
            : new TypeTestPattern(HandBuiltModel.Node(), type, binding) { MovesScrutinee = arm.StartsWith("owned-arm", StringComparison.Ordinal) };
        Expression yielded = arm == "owned-arm-keeping" ? Ref(fallback) : Ref(binding);
        var choice = new SwitchExpression(HandBuiltModel.Node(), scrutinee,
        [
            new SwitchArm(HandBuiltModel.Node(), pattern, null, yielded),
            new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Optional(type), null), null, Ref(fallback)),
        ], type);
        var ownership = tier switch
        {
            "borrowed" => OwnershipKind.Borrowed,
            "frozen" => OwnershipKind.Frozen,
            _ => OwnershipKind.Owned,
        };
        List<Parameter> parameters = [new Parameter("g", type, new ParameterModifier(IsReadonly: false, IsRef: false, ownership))];
        if(awaited)
        {
            parameters.Add(new Parameter("n", f.Int32));
        }

        var touch = new Method("Touch", f.Void, parameters, new MemberModifiers { IsStatic = true })
        {
            DeclaringType = f.Sink,
        };
        var other = f.Local("other", f.Optional(type), OwnershipKind.Owned);
        var lent = enclosing switch
        {
            "switch" => f.Selected("switch", choice, Ref(fallback)),
            "coalesce" => new CoalesceExpression(HandBuiltModel.Node(), Ref(other), choice, type),
            _ => choice,
        };
        var call = awaited ? f.Call(touch, lent, Drop(f.Local("pending", f.Task))) : f.Call(touch, lent);
        Statement[] declared = enclosing == "coalesce" ? [Declare(other, f.Call(make))] : [];
        var body = HandBuiltModel.Block([Declare(maybe, f.Call(make)), .. declared, Declare(fallback, Fresh(type)), Run(call)]);
        return (call, yielded, binding, body);
    }
}