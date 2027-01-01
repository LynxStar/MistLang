using Mist.ProgramAnalysis.Flow;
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

[Trait("Tier", "2")]
public sealed class LocalLifetimeDecisionTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData("tuple holding a call", true)]
    [InlineData("tuple of literals", false)]
    [InlineData("spread of a call", true)]
    [InlineData("spread of a local", false)]
    public void ALaterTupleOrSpreadArgumentSettlesTheHandOffOnlyWhenWhatItHoldsMayThrow(string shape, bool settlesLater)
    {
        var t = f.Local("t");
        var passed = Ref(t);
        var pair = f.Model.Interner.GetOrCreateTupleType([f.Int32, f.Int32]);
        var both = new Method("Both", pair, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        Expression later = shape switch
        {
            "tuple holding a call" => f.Tuple(f.Call(f.Risky), HandBuiltModel.Literal(f.Int32, 1)),
            "tuple of literals" => f.Tuple(HandBuiltModel.Literal(f.Int32, 1), HandBuiltModel.Literal(f.Int32, 2)),
            "spread of a call" => new SpreadExpression(HandBuiltModel.Node(), f.Call(both), pair),
            _ => new SpreadExpression(HandBuiltModel.Node(), Ref(f.Local("both", pair)), pair),
        };
        var send = new Method("Send", f.Void, [new Parameter("t", f.Token), new Parameter("n", pair)], new MemberModifiers { IsStatic = true })
        { DeclaringType = f.Sink };
        var plan = Plan(Declare(t, f.New(1)), Run(f.Call(f.Risky)), Run(f.Call(send, passed, later)));

        var handoff = new LifetimeMark(t, Owned: false, AtArgument: settlesLater);
        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(t));
        Assert.Equal(settlesLater ? [] : [handoff], plan.MarksAfter(passed));
        Assert.Equal(settlesLater ? [handoff] : [], plan.MarksAfter(later, atArgument: true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASelectionPassedThroughANonResultPropagationIsHandedOnAsTheBareSelectionIs(bool propagated)
    {
        var token = f.Local("token");
        var other = f.Local("other");
        var chosen = Ref(token);
        var node = HandBuiltModel.Node();
        var selection = new SwitchExpression(node, f.Condition(),
            [new SwitchArm(node, new CatchAllPattern(node, f.Boolean, null), f.Condition(), chosen),
                new SwitchArm(node, new CatchAllPattern(node, f.Boolean, null), null, Ref(other))], f.Token);
        var later = f.Call(f.Risky);
        Expression passed = propagated ? new ResultIdentityExpression(node, selection) : selection;
        var plan = Plan(Declare(token, f.New(1)), Declare(other, f.New(2)), Run(f.Call(f.Pair, passed, later)));

        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(token));
        Assert.Empty(plan.MarksAfter(chosen));
        var handoff = Assert.Single(plan.MarksAfter(later, atArgument: true), mark => ReferenceEquals(mark.Owner, token));
        Assert.False(handoff.Owned);
        Assert.NotNull(plan.ArgumentSelectionAt(chosen));
        Assert.Same(plan.ArgumentSelectionAt(chosen), handoff.Choice?.Selection);
    }

    [Fact]
    public void AWithBindingSelectedBeforeALaterArgumentThatThrowsIsStillReleasedByItsScope()
    {
        var optional = new UnionType([f.Once, f.Void]);
        var x = new LocalVariable("x", optional) { IsContextBound = true };
        var y = f.Local("y", optional);
        var chosen = Ref(x);
        // A coalesce always evaluates its left side, so every path selects x before the later argument; a switch arm keeping x would mask the decision.
        var selection = new CoalesceExpression(HandBuiltModel.Node(), chosen, Ref(y), f.Once);
        var later = f.Call(f.Risky);
        var consume = new Method("Consume", f.Void, [Owned("value", f.Once), new Parameter("n", f.Int32)], new MemberModifiers { IsStatic = true })
        { DeclaringType = f.Sink };
        var open = new Method("Open", optional, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var scope = With(f.Call(open), HandBuiltModel.Block(Run(f.Call(consume, selection, later))), x);
        var plan = Plan(Declare(y, f.Call(open)), scope);

        Assert.Equal<(object, LifetimeRelease)?>((x, LifetimeRelease.Guarded), plan.ReleaseAt(scope));
        Assert.Empty(plan.MarksAfter(chosen));
        var handoff = Assert.Single(plan.MarksAfter(later, atArgument: true), mark => ReferenceEquals(mark.Owner, x));
        Assert.False(handoff.Owned);
        Assert.Same(plan.ArgumentSelectionAt(chosen), handoff.Choice?.Selection);
    }

    [Fact]
    public void ACompoundAssignmentGivesItsTargetTheFreshResult()
    {
        var t = f.Local("t");
        var plus = new Operator(OperatorKind.Plus, f.Token, [new Parameter("left", f.Token), new Parameter("right", f.Int32)], new MemberModifiers { IsStatic = true })
        { DeclaringType = f.Token };
        var compound = new CompoundAssignmentExpression(
            HandBuiltModel.Node(), Ref(t), BinaryOperatorKind.Add, HandBuiltModel.Literal(f.Int32, 1), f.Token, plus, IncrementForm.None);
        var plan = Plan(Declare(t, f.New(1)), Run(compound));

        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(t));
        Assert.Equal([new LifetimeMark(t, Owned: true)], plan.MarksAfter(compound));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACoalescingAssignmentHandsItsSourceOnOnlyOnThePathThatStores(bool toField)
    {
        var optional = new UnionType([f.Token, f.Void]);
        var slot = f.Local("slot", optional);
        var spare = new Field("Spare", optional, OwnershipKind.Unrestricted, default) { DeclaringType = f.Holder };
        var t = f.Local("t");
        var moved = Ref(t);
        var store = new AssignmentExpression(HandBuiltModel.Node(), toField ? Ref(spare) : Ref(slot), moved, f.Token, isCoalescing: true);
        var absent = new VoidLiteralExpression(HandBuiltModel.Node(), VoidReading.Absence, optional);
        var plan = Plan(Declare(slot, absent), Declare(t, f.New(1)), Run(store));

        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(t));
        Assert.Equal([new LifetimeMark(t, Owned: false)], plan.MarksAfter(moved));
        Assert.Equal(toField ? [] : [new LifetimeMark(slot, Owned: true)], plan.MarksAfter(store));
    }

    private static LifetimePlan Plan(params Statement[] statements)
    {
        return LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(statements));
    }
}