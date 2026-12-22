using System.Text.RegularExpressions;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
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

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("optional", true)]
    [InlineData("optional", false)]
    [InlineData("union", true)]
    [InlineData("union", false)]
    public void AYieldedStructLentToAWiderParameterFillsTheParametersLoanInEveryArm(string wider, bool mixed)
    {
        var type = f.DisciplinedValue("struct", SubstructuralDiscipline.Linear);
        var parameter = wider == "optional" ? f.Optional(type) : new UnionType([type, f.Token]);
        var (choice, _, source) = Yielding(type, result: parameter);
        if(!mixed)
        {
            choice = new SwitchExpression(HandBuiltModel.Node(), f.Selected("switch", f.Call(Make(type)), f.Call(Make(type))), choice.Arms, parameter);
        }

        var emitted = Emitted(HandBuiltModel.Block(Declare(source, f.Call(Make(type))), Run(f.Call(Touch(parameter), choice))));

        var declared = Regex.Match(emitted, @"scoped (?<loan>\S+) (?<name>__e\d+) = default;");
        Assert.True(declared.Success, emitted);
        var name = declared.Groups["name"].Value;
        Assert.Equal(2, Regex.Count(emitted, $@"\b{name} = new {Regex.Escape(declared.Groups["loan"].Value)}\(ref "));
        Assert.Contains($"Sink.Touch({name})", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("NullRef", emitted, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AYieldedStructCoalescedFromAWiderSwitchIsStoredAsTheSwitchsType()
    {
        var type = f.DisciplinedValue("struct", SubstructuralDiscipline.Linear);
        var (choice, _, source) = Yielding(type, result: f.Optional(type));
        var coalesced = new CoalesceExpression(HandBuiltModel.Node(), choice, Ref(source), type);

        var emitted = Emitted(HandBuiltModel.Block(Declare(source, f.Call(Make(type))), Run(f.Call(Touch(type), coalesced))));

        var declared = Regex.Match(emitted, @"scoped ref (?<type>\S+\?) (?<name>__e\d+) = ref ");
        Assert.True(declared.Success, emitted);
        Assert.Equal(2, Regex.Count(emitted, $@"\b{declared.Groups["name"].Value} = ref \(new {Regex.Escape(declared.Groups["type"].Value)}\[\]"));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("struct", 2)]
    [InlineData("struct", 3)]
    [InlineData("class", 2)]
    [InlineData("class", 3)]
    public void ASelectionYieldedThroughSeveralSwitchesIsEvaluatedOnce(string shape, int yields)
    {
        var type = f.DisciplinedValue(shape, SubstructuralDiscipline.Linear);
        var (choice, _, source) = Yielding(type);
        for(var i = 1; i < yields; i++)
        {
            choice = Onward(choice);
        }

        var emitted = Emitted(HandBuiltModel.Block(Declare(source, f.Call(Make(type))), Run(f.Call(Touch(type), choice))));

        Assert.Equal(2, Regex.Count(emitted, @"Sink\.Make\(\)"));
        Assert.Contains("Sink.Touch(", emitted, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnOwningSwitchInAnArmOfAYieldedStructSelectionIsEvaluatedOnce()
    {
        var type = f.DisciplinedValue("struct", SubstructuralDiscipline.Linear);
        var source = f.Local("source", type, OwnershipKind.Owned);
        var tested = f.Local("tested", type, OwnershipKind.Borrowed);
        var owning = new SwitchExpression(HandBuiltModel.Node(), f.Call(Make(type)),
        [
            new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), type, tested), f.Condition(), f.Call(Make(type))),
            new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), type, null), null, f.Call(Make(type))),
        ], type);
        var choice = Onward(f.Selected("switch", owning, Ref(source)));

        var emitted = Emitted(HandBuiltModel.Block(Declare(source, f.Call(Make(type))), Run(f.Call(Touch(type), choice))));

        Assert.Equal(4, Regex.Count(emitted, @"Sink\.Make\(\)"));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AYieldedStructSelectionIsEvaluatedOnceWhereAnInitializerScopesAStackOnlyReceiver()
    {
        var type = f.DisciplinedValue("struct", SubstructuralDiscipline.Linear);
        var source = f.Local("source", type, OwnershipKind.Owned);
        var read = f.Local("read", type, OwnershipKind.Borrowed);
        var lease = new Method("MakeLease", f.Lease, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var count = new Method("Count", f.Int32, [], default) { DeclaringType = f.Lease };
        var counted = new InvocationExpression(HandBuiltModel.Node(),
            new MemberAccessExpression(HandBuiltModel.Node(), f.Call(lease), count.Name, f.Int32), [], f.Int32, count, []);
        var choice = new SwitchExpression(HandBuiltModel.Node(), Onward(f.Selected("switch", f.Call(Make(type)), Ref(source))),
        [
            new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), type, read), f.Condition(), counted),
            new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), type, null), null, Drop(f.Local("pending", f.ValueTaskOf(f.Int32)))),
        ], f.Int32);

        var emitted = Emitted(HandBuiltModel.Block(Declare(source, f.Call(Make(type))), Declare(f.Local("picked", f.Int32), choice)));

        Assert.Equal(2, Regex.Count(emitted, @"Sink\.Make\(\)"));
        Assert.Contains("await pending", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("struct")]
    [InlineData("class")]
    public void ALocalReadBeforeAYieldedSelectionThatWritesItIsStoredFirst(string shape)
    {
        var type = f.DisciplinedValue(shape, SubstructuralDiscipline.Linear);
        var n = f.Local("n", f.Int32);
        var (value, source) = Writing(type, n);
        var sum = new Method("Sum", f.Int32, [new Parameter("x", f.Int32), .. Touch(type).ParametersList], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };

        var emitted = Emitted(HandBuiltModel.Block(Declare(source, f.Call(Make(type))), Declare(n, f.Call(Count())), Run(f.Call(sum, Ref(n), value))));

        var read = Regex.Match(emitted, @"\b(?<old>__e\d+) = n;");
        Assert.True(read.Success, emitted);
        Assert.True(read.Index < emitted.IndexOf("n = ", emitted.IndexOf("Sink.Count()", StringComparison.Ordinal), StringComparison.Ordinal), emitted);
        Assert.Contains($"Sink.Sum({read.Groups["old"].Value}, ", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("struct", "local")]
    [InlineData("class", "local")]
    [InlineData("struct", "field")]
    [InlineData("class", "field")]
    [InlineData("struct", "reference")]
    [InlineData("class", "reference")]
    public void ACompoundTargetIsReadBeforeAYieldedSelectionInItsValue(string shape, string target)
    {
        var type = f.DisciplinedValue(shape, SubstructuralDiscipline.Linear);
        var n = f.Local("n", f.Int32);
        var (value, source) = Writing(type, n);
        var (written, location) = Target(target, n);
        var update = new CompoundAssignmentExpression(HandBuiltModel.Node(), written, BinaryOperatorKind.Add,
            f.Call(Touch(type, returns: f.Int32), value), f.Int32, null, IncrementForm.None);

        var emitted = Emitted(HandBuiltModel.Block(Declare(source, f.Call(Make(type))), Declare(n, f.Call(Count())), Run(update)));

        var read = Regex.Match(emitted, $@"var (?<old>__e\d+) = (?<place>{location});");
        Assert.True(read.Success, emitted);
        Assert.True(read.Index < emitted.LastIndexOf("Sink.Make(", StringComparison.Ordinal), emitted);
        Assert.Contains($"{read.Groups["place"].Value} = ({read.Groups["old"].Value} += Sink.Touch(", emitted, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ATargetReturnedByReferenceIsLocatedBeforeAYieldedSelectionStoredInIt()
    {
        var type = f.DisciplinedValue("struct", SubstructuralDiscipline.Linear);
        var n = f.Local("n", f.Int32);
        var (value, source) = Writing(type, n);
        var store = new AssignmentExpression(HandBuiltModel.Node(), f.Call(Slot()), f.Call(Touch(type, returns: f.Int32), value), f.Int32);

        var emitted = Emitted(HandBuiltModel.Block(Declare(source, f.Call(Make(type))), Declare(n, f.Call(Count())), Run(store)));

        var located = Regex.Match(emitted, @"ref \S+ (?<slot>__e\d+) = ref Sink\.Slot\(\);");
        Assert.True(located.Success, emitted);
        Assert.True(located.Index < emitted.LastIndexOf("Sink.Make(", StringComparison.Ordinal), emitted);
        Assert.Contains($"{located.Groups["slot"].Value} = Sink.Touch(", emitted, StringComparison.Ordinal);
        _ = Assert.Single(Regex.Matches(emitted, @"Sink\.Slot\(\)"));
    }

    private (Expression Written, string Location) Target(string target, LocalVariable n)
    {
        var field = new Field("Total", f.Int32, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        return target switch
        {
            "field" => (Ref(field), @"\S*Total"),
            "reference" => (f.Call(Slot()), @"__e\d+"),
            _ => (Ref(n), "n"),
        };
    }

    private (SwitchExpression Value, LocalVariable Source) Writing(IMistType type, LocalVariable written)
    {
        var source = f.Local("source", type, OwnershipKind.Owned);
        var make = new Method("Make", type, [new Parameter("v", f.Int32)], new MemberModifiers { IsStatic = true, IsOwned = true }) { DeclaringType = f.Sink };
        return (Onward(f.Selected("switch", f.Call(make, Assign(written, f.Call(Count()))), Ref(source))), source);
    }

    private Method Count()
    {
        return new Method("Count", f.Int32, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
    }

    private Method Slot()
    {
        return new Method("Slot", f.Int32, [], new MemberModifiers { IsStatic = true, IsRef = true }) { DeclaringType = f.Sink };
    }

    private SwitchExpression Onward(Expression scrutinee)
    {
        var bound = f.Local("onward", scrutinee.Type, OwnershipKind.Borrowed);
        return new SwitchExpression(HandBuiltModel.Node(), scrutinee,
            [new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), scrutinee.Type, bound), null, Ref(bound))], scrutinee.Type);
    }

    private (SwitchExpression Choice, Expression Fresh, LocalVariable Source) Yielding(IMistType type, bool mixed = true, IMistType? result = null)
    {
        var source = f.Local("source", type, OwnershipKind.Owned);
        var bound = f.Local("bound", type, OwnershipKind.Borrowed);
        var fresh = f.Call(Make(type));
        var choice = new SwitchExpression(HandBuiltModel.Node(), mixed ? f.Selected("switch", fresh, Ref(source)) : Ref(source),
        [
            new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), type, bound), f.Condition(), Ref(bound)),
            new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), type, null), null, Ref(source)),
        ], result ?? type);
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