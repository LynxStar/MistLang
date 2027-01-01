using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;
using static Mist.Tests.Helpers.PatternFragments;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class SwitchFieldLifetimeTests
{
    private readonly PatternFragments patterns = new();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ArmsBorrowTheSameFieldUntilTheSwitchEndsItsOwner(bool guardPasses)
    {
        var u = patterns.U;
        var owner = Call(u.Static("Find", u.Gauge));
        var field = Hold(u.Gauge, "Blade", u.Blade);
        var scrutinee = Access(owner, field);
        var guarded = new LocalVariable("guarded", u.Blade);
        var later = new LocalVariable("later", u.Blade);
        var mutate = UsesFragments.Call(u.Method(u.Blade, "Mutate", patterns.Boolean, ThisTier.Borrowed), Ref(guarded));
        var condition = HandBuiltModel.Literal(patterns.Boolean, guardPasses);
        var guard = guardPasses ? patterns.Or(mutate, condition) : patterns.And(mutate, condition);
        var read = UsesFragments.Call(u.Method(u.Blade, "Read", u.F.Int32, ThisTier.Frozen), Ref(later));
        var first = Arm(Test(u.Blade, guarded), Number(), guard);
        var fallback = Arm(Any(u.Blade, later), read);
        var choice = Switch(scrutinee, u.F.Int32, first, fallback);
        var found = Check(HandBuiltModel.Block(Run(choice)));

        Assert.Empty(found.Uses);
        Assert.Empty(found.Rows);
        Assert.Same(owner, found.Annotation.SwitchFieldOwners[choice]);
        Assert.Equal(Holder.Borrowed, found.Annotation.Tiers[guarded]);
        Assert.Equal(Holder.Borrowed, found.Annotation.Tiers[later]);
        Assert.All(choice.Arms, arm =>
        {
            var bind = new FlowStep(FlowStepKind.Bind, arm.Pattern, arm.Pattern.Binding);
            var grant = Assert.Single(UsesTable.Of(bind, found.View).SelectMany(call => call.Uses));
            Assert.Equal(UseAction.Borrow, grant.Action);
            Assert.Equal(new Place(owner).Field(field), grant.Place);
        });

        var graph = FlowGraphBuilder.Build(found.View.Body!);
        var walk = new OwnershipWalk(step => UsesTable.Of(step, found.View), found.View.Order);
        var solution = FlowSolution<OwnershipState>.Solve(graph, walk, OwnershipState.Empty);
        var endings = new List<FlowStep>();
        solution.Replay((_, step) => endings.AddRange(UsesTable.Of(step, found.View).SelectMany(call => call.Uses)
            .Where(use => use.Action == UseAction.End && ReferenceEquals(use.Place.Root, owner)).Select(_ => step)));

        var ending = Assert.Single(endings);
        Assert.Equal(new FlowStep(FlowStepKind.EndSelection, choice), ending);
    }

    [Fact]
    public void ALoanOfTheHeldFieldCannotLeaveTheSwitchAsItsResult()
    {
        var u = patterns.U;
        var owner = Call(u.Static("Find", u.Gauge));
        var binding = new LocalVariable("arm", u.Inner.Type);
        var arm = Arm(Test(binding.Type, binding), Ref(binding));
        var choice = Switch(Access(owner, u.Inner), binding.Type, arm);
        var result = Local("result", binding.Type, OwnershipKind.Borrowed);
        var found = Check(HandBuiltModel.Block(Declare(result, choice)));

        var conflict = Assert.Single(found.Uses, refusal => refusal.Step.Kind == FlowStepKind.EndSelection);
        Assert.Equal(UseAction.End, conflict.Refusal.Use.Action);
        Assert.Equal(new Place(owner), conflict.Refusal.Use.Place);
        Assert.Same(choice, conflict.Refusal.Lent?.Until);
        var report = Assert.Single(OwnershipReports.Of(conflict.Step, new StepRefusals([conflict.Refusal], []), found.View));
        Assert.Same(ProgramAnalysisDiagnostics.LeaseViolation, report.Descriptor);
    }

    [Fact]
    public void AFieldTypeTestStillEndsTheReceiverWithTheCondition()
    {
        var u = patterns.U;
        var owner = Call(u.Static("Find", u.Gauge));
        var binding = new LocalVariable("matched", u.Inner.Type);
        var condition = patterns.Is(Access(owner, u.Inner), Test(binding.Type, binding));
        var found = Check(HandBuiltModel.Block(new IfStatement(condition, HandBuiltModel.Block(), null)));

        Assert.Empty(found.Annotation.SwitchFieldOwners);
        var conflict = Assert.Single(found.Uses);
        Assert.Equal(new FlowStep(FlowStepKind.End, condition), conflict.Step);
        Assert.Equal(new Place(owner), conflict.Refusal.Use.Place);
        var report = Assert.Single(OwnershipReports.Of(conflict.Step, new StepRefusals([conflict.Refusal], []), found.View));
        Assert.Same(ProgramAnalysisDiagnostics.LeaseViolation, report.Descriptor);
    }

    [Fact]
    public void AFieldOfAStoredOwnerDoesNotGetSwitchCleanup()
    {
        var u = patterns.U;
        var local = Local("owner", u.Gauge, OwnershipKind.Owned);
        var binding = new LocalVariable("arm", u.Inner.Type);
        var choice = Switch(Access(Ref(local), u.Inner), u.F.Int32, Arm(Test(binding.Type, binding), Number()));
        var found = Check(HandBuiltModel.Block(Declare(local, Call(u.Static("Find", u.Gauge))), Run(choice)));

        Assert.Empty(found.Uses);
        Assert.Empty(found.Rows);
        Assert.Empty(found.Annotation.SwitchFieldOwners);
        Assert.Equal(Holder.Borrowed, found.Annotation.Tiers[binding]);
    }

    [Theory]
    [InlineData(ThisTier.Frozen)]
    [InlineData(ThisTier.Borrowed)]
    public void AReadonlyStructFieldOnlyGrantsAFrozenPatternLease(ThisTier required)
    {
        var u = patterns.U;
        var owner = Call(u.Static("Find", u.Gauge));
        var field = new Field("Blade", u.Blade, OwnershipKind.Unrestricted, new MemberModifiers { IsReadonly = true }) { DeclaringType = u.Gauge };
        u.Gauge.FieldsList.Add(field);
        var binding = new LocalVariable("arm", u.Blade);
        var use = UsesFragments.Call(u.Method(u.Blade, "Use", u.F.Int32, required), Ref(binding));
        var choice = Switch(Access(owner, field), u.F.Int32, Arm(Test(u.Blade, binding), use));
        var found = Check(HandBuiltModel.Block(Run(choice)));

        Assert.Same(owner, found.Annotation.SwitchFieldOwners[choice]);
        Assert.Equal(Holder.Frozen, found.Annotation.Tiers[binding]);
        Assert.Empty(found.Rows);
        if(required == ThisTier.Borrowed)
        {
            var refusal = Assert.Single(found.Uses);
            Assert.Equal(Holder.Frozen, refusal.Refusal.Holder);
            Assert.Equal(new Place(binding), refusal.Refusal.Use.Place);
        }
        else
        {
            Assert.Empty(found.Uses);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheStatementHoldsNoOwnerTheSwitchEndsHoweverItIsConverted(bool converted)
    {
        var c = new CheckFragments();
        var slots = c.U.F;
        slots.Rig.MethodsList.Add(new Method("Drop", slots.Int32, [], default) { DeclaringType = slots.Rig });
        var made = UsesFragments.New(slots.Rig, null, []);
        var choice = Switch(Access(converted ? LifetimeFragments.Converted(made, "cast") : made, slots.First), slots.Int32,
            Arm(Any(slots.Engine), HandBuiltModel.Literal(slots.Int32, 1L)));
        _ = c.Static("Outer", [], new LocalDeclarationStatement(new LocalVariable("n", slots.Int32), choice));

        var graphs = new FlowGraphs(slots.Model.Model);
        Assert.Same(made, c.Results(_ => Promise.None, graphs).SwitchFieldOwner(choice));
        Assert.NotEmpty(LentValues.HeldReceivers(graphs, Run(choice)));
        Assert.Empty(LentValues.Within(graphs, choice));
        Assert.Empty(LentValues.Initializing(graphs, choice));
        Assert.Empty(LentValues.InitializerReceivers(graphs, choice));
    }

    private BodyFindings Check(Block body)
    {
        var view = patterns.U.View(body);
        return BodyCheck.Check(new FlowGraphs(), new CheckedBody(body, [body], Holder.Owner) { Body = body }, view.Signatures, view.Clones);
    }

    private LiteralExpression Number()
    {
        return HandBuiltModel.Literal(patterns.U.F.Int32, 1L);
    }
}