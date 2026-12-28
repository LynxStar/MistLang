using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

/// <summary>
/// A <c>??</c> or a switch meets a target exactly when every operand or arm does, each with the facts in hand where
/// it was evaluated (runtime-dependent-values Requirement 2).
/// </summary>
[Trait("Tier", "2")]
public sealed class OperandSlotDecisionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly FlowGraphs graphs = new();
    private readonly FactReading reading;
    private readonly TypeParameter length;
    private readonly SlotCapture own;
    private readonly SlotCapture first;
    private readonly SlotCapture second;
    private readonly Value n;
    private readonly Value m;

    public OperandSlotDecisionTests()
    {
        reading = new FactReading(graphs);
        length = slots.Array.TypeParametersList[1];
        own = slots.Capture(new LocalVariable("k", slots.Int));
        first = slots.Capture(new LocalVariable("m", slots.Int));
        second = slots.Capture(new LocalVariable("m", slots.Int));
        n = graphs.FactValues.Create(slots.Int, "n", HandBuiltModel.Node());
        m = graphs.FactValues.Create(slots.Int, "m", HandBuiltModel.Node());
    }

    private SlotMeeting Exact => new([own]);

    private IMistType Target => slots.ArrayOf(own.Value);

    private IMistType Unknown => slots.Refinements.Built.Interner.GetOrCreateUnknownValue(slots.Int);

    private IMistType Optional(IMistType held)
    {
        return slots.Refinements.Built.Interner.GetOrCreateUnionType([held, slots.Refinements.Built.Type("Void")]);
    }

    private SwitchExpression Switch(IMistType type, params Expression[] results)
    {
        var scrutinee = HandBuiltRefinements.Local(slots.Int, "n");
        return new SwitchExpression(
            HandBuiltModel.Node(), scrutinee, [.. results.Select(result => new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), slots.Int, null), null, result))], type);
    }

    private FactState Holding(Value mine, Value theirs)
    {
        return FactState.Empty with { Bindings = Bindings.Empty.Set(own, m).Set(first, mine).Set(second, theirs) };
    }

    [Fact]
    public void ASwitchMeetsATargetsOneValueSlotOnlyWhereEveryArmHoldsThatValue()
    {
        var switched = Switch(slots.ArrayOf(Unknown), slots.Create(first), slots.Create(second));

        var unproven = SlotIdentity.Judge(Holding(m, n), switched, Target, reading, meeting: Exact);

        Assert.Null(SlotIdentity.Judge(Holding(m, m), switched, Target, reading, meeting: Exact));
        Assert.Equal(("m", "k"), (unproven?.Left, unproven?.Right));
    }

    [Fact]
    public void ASwitchTypedWithTheTargetsOwnSlotStillMeetsItThroughEachArm()
    {
        var switched = Switch(Target, slots.Create(first), slots.Create(second));

        Assert.NotNull(SlotIdentity.Judge(Holding(n, n), switched, Target, reading, meeting: Exact));
        Assert.Null(SlotIdentity.Judge(Holding(m, m), switched, Target, reading, meeting: Exact));
    }

    [Fact]
    public void ACoalesceMeetsTheTargetThroughTheValueItsLeftHoldsAndThroughItsRight()
    {
        var o = new LocalVariable("o", Optional(slots.ArrayOf(Unknown)));
        var held = graphs.FactValues.Create(o.Type, "o", HandBuiltModel.Node());
        var coalesce = new CoalesceExpression(HandBuiltModel.Node(), HandBuiltRefinements.Read(o), slots.Create(first), slots.ArrayOf(Unknown));
        FactState state(Value inside, Value right)
        {
            return Holding(right, m) with { Bindings = Holding(right, m).Bindings.Set(o, held).Set(new MemberHolder(held, length), inside) };
        }

        Assert.Null(SlotIdentity.Judge(state(m, m), coalesce, Target, reading, meeting: Exact));
        Assert.NotNull(SlotIdentity.Judge(state(n, m), coalesce, Target, reading, meeting: Exact));
        Assert.NotNull(SlotIdentity.Judge(state(m, n), coalesce, Target, reading, meeting: Exact));
    }

    [Fact]
    public void AnAbsentLeftHoldsNoSlotAndANestedCoalesceIsMetThroughEachOfItsOperands()
    {
        var absent = new VoidLiteralExpression(HandBuiltModel.Node(), VoidReading.Absence, Optional(slots.ArrayOf(Unknown)));
        var inner = new CoalesceExpression(HandBuiltModel.Node(), absent, slots.Create(second), slots.ArrayOf(Unknown));
        var coalesce = new CoalesceExpression(HandBuiltModel.Node(), absent, inner, slots.ArrayOf(Unknown));

        Assert.Null(SlotIdentity.Judge(Holding(n, m), coalesce, Target, reading, meeting: Exact));
        Assert.NotNull(SlotIdentity.Judge(Holding(m, n), coalesce, Target, reading, meeting: Exact));
    }

    [Fact]
    public void EachArmIsMetWithTheFactsInHandWhereItWasEvaluated()
    {
        var arm = slots.Create(first);
        var switched = Switch(slots.ArrayOf(Unknown), arm);
        var joined = FactState.Empty with { Bindings = Bindings.Empty.Set(own, m) };
        var evaluation = new FlowStep(FlowStepKind.Evaluate, arm);
        var replay = ProofReplay.For([evaluation, new FlowStep(FlowStepKind.Evaluate, switched)]).After(evaluation, Holding(m, n));

        Assert.NotNull(SlotIdentity.Judge(joined, switched, Target, reading, meeting: Exact));
        Assert.Null(SlotIdentity.Judge(joined, switched, Target, reading, meeting: Exact with { Replay = replay }));
    }

    [Fact]
    public void AnArmAlreadyRefusedWhereItWasEvaluatedOwesNothingMoreAtTheStore()
    {
        var refused = slots.Create(second);
        var switched = Switch(slots.ArrayOf(Unknown), slots.Create(first), refused);
        var meeting = Exact with { Replay = ProofReplay.Empty.Refusing([refused]) };

        Assert.NotNull(SlotIdentity.Judge(Holding(m, n), switched, Target, reading, meeting: Exact));
        Assert.Null(SlotIdentity.Judge(Holding(m, n), switched, Target, reading, meeting: meeting));
        Assert.NotNull(SlotIdentity.Judge(Holding(n, n), switched, Target, reading, meeting: meeting));
    }

    [Fact]
    public void OnlyACoalesceOrASwitchOwesThroughItsOperands()
    {
        var switched = Switch(Target, slots.Create(first));

        Assert.False(SlotIdentity.Owes(switched, Target));
        Assert.True(SlotIdentity.OwesThroughOperands(switched, Target));
        Assert.Equal(SlotIdentity.Owes(slots.Create(first), Target), SlotIdentity.OwesThroughOperands(slots.Create(first), Target));
        Assert.Empty(SlotIdentity.Parts(slots.Create(first)));
        Assert.Same(switched.Arms[0].Result, Assert.Single(SlotIdentity.Parts(switched)));
    }
}