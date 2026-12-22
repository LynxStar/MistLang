using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class LocalLifetimeTests
{
    private readonly LifetimeFragments f = new();

    [Fact]
    public void ADeclarationTakingTheLocalWholeMovesTheObligationToTheDestination()
    {
        var t = f.Local("t");
        var r = f.Local("r");
        var plan = Plan(Declare(t, f.New(1)), Declare(r, Ref(t)));

        Assert.Equal(LifetimeRelease.None, plan.Release(t));
        Assert.Equal(LifetimeRelease.AtExit, plan.Release(r));
    }

    [Fact]
    public void AChainOfTransfersLeavesOnlyTheLastOwner()
    {
        var a = f.Local("a");
        var b = f.Local("b");
        var c = f.Local("c");
        var plan = Plan(Declare(a, f.New(1)), Declare(b, Ref(a)), Declare(c, Ref(b)));

        Assert.Equal([LifetimeRelease.None, LifetimeRelease.None, LifetimeRelease.AtExit], [plan.Release(a), plan.Release(b), plan.Release(c)]);
    }

    /// <summary>
    /// The destination's first value is gone, so the second is a fresh lifetime it owes, and the source
    /// owes nothing once it is taken, except across the throw that can come first.
    /// </summary>
    [Fact]
    public void AssigningIntoAConsumedDestinationGivesItTheSourcesObligation()
    {
        var a = f.Local("a");
        var b = f.Local("b");
        var source = Ref(a);
        var assignment = Assign(b, source);
        var plan = Plan(Declare(a, f.New(1)), Declare(b, f.New(2)), Run(Drop(b)), Run(assignment));

        Assert.Equal(LifetimeRelease.Guarded, plan.Release(a));
        Assert.Equal(LifetimeRelease.Guarded, plan.Release(b));
        Assert.Equal([new LifetimeMark(a, Owned: false)], plan.MarksAfter(source));
        Assert.Equal([new LifetimeMark(b, Owned: true)], plan.MarksAfter(assignment));
    }

    [Fact]
    public void AMoveOutOfAnInnerBlockLeavesTheOuterDestinationOwing()
    {
        var r = f.Local("r");
        var t = f.Local("t");
        var plan = Plan(
            Declare(r, null),
            HandBuiltModel.Block(Declare(t, f.New(1)), Run(Assign(r, Ref(t)))),
            Run(f.Call(f.Risky)));

        Assert.Equal(LifetimeRelease.None, plan.Release(t));
        Assert.Equal(LifetimeRelease.Guarded, plan.Release(r));
    }

    [Fact]
    public void ADropOnOneBranchLeavesTheOtherBranchOwing()
    {
        var t = f.Local("t");
        var drop = Drop(t);
        var plan = Plan(Declare(t, f.New(1)), f.If(HandBuiltModel.Block(Run(drop))));

        Assert.Equal(LifetimeRelease.Guarded, plan.Release(t));
        Assert.Equal([new LifetimeMark(t, Owned: false)], plan.MarksAfter(((MemberAccessExpression)drop.Receiver).Receiver));
    }

    [Fact]
    public void AReturnOnOneBranchLeavesTheOtherBranchOwing()
    {
        var t = f.Local("t");
        var returned = Ref(t);
        var plan = Plan(Declare(t, f.New(1)), f.If(HandBuiltModel.Block(Return(returned))), Return(f.New(2)));

        Assert.Equal(LifetimeRelease.Guarded, plan.Release(t));
        Assert.Equal([new LifetimeMark(t, Owned: false)], plan.MarksAfter(returned));
    }

    [Fact]
    public void ALocalHandedOnBeforeAnythingCanThrowIsReleasedNowhere()
    {
        var t = f.Local("t");

        Assert.Equal(LifetimeRelease.None, Plan(Declare(t, f.New(1)), Return(Ref(t))).Release(t));
        Assert.Equal(LifetimeRelease.None, Plan(Declare(t, f.New(1)), Run(f.Call(f.Take, Ref(t)))).Release(t));
    }

    /// <summary>
    /// A throw from the call before the hand-off leaves the scope with the value still owned, so the
    /// release must survive -- guarded, since the path that reaches the hand-off owes nothing.
    /// </summary>
    [Fact]
    public void AStepThatMayThrowBeforeTheHandOffKeepsTheRelease()
    {
        var t = f.Local("t");
        var plan = Plan(Declare(t, f.New(1)), Run(f.Call(f.Risky)), Run(f.Call(f.Take, Ref(t))));

        Assert.Equal(LifetimeRelease.Guarded, plan.Release(t));
    }

    [Fact]
    public void AnArgumentIsHandedOnAfterTheLastArgumentThatMayStillThrow()
    {
        var t = f.Local("t");
        var passed = Ref(t);
        var later = f.Call(f.Risky);
        var plan = Plan(Declare(t, f.New(1)), Run(f.Call(f.Pair, passed, later)));

        Assert.Empty(plan.MarksAfter(passed));
        Assert.Equal(LifetimeRelease.Guarded, plan.Release(t));
        Assert.Equal([new LifetimeMark(t, Owned: false, AtArgument: true)], plan.MarksAfter(later, atArgument: true));
    }

    [Fact]
    public void ASelectedOwnerIsHandedOnOnlyAfterTheLaterArgument()
    {
        var token = f.Local("token");
        var chosen = Ref(token);
        var fresh = f.New(2);
        var node = HandBuiltModel.Node();
        var selection = new SwitchExpression(node, f.Condition(),
            [new SwitchArm(node, new CatchAllPattern(node, f.Boolean, null), f.Condition(), chosen),
                new SwitchArm(node, new CatchAllPattern(node, f.Boolean, null), null, fresh)], f.Token);
        var location = new IndexExpression(node, Ref(f.Local("items", f.Model.Interner.GetOrCreateConstructedType(
            f.Model.Type("Array<,>"), [f.Int32]))), f.Call(f.Risky), f.Int32);
        var pair = new Method("Pair", f.Void, [Owned("t", f.Token), new Parameter("n", f.Int32,
            new ParameterModifier(false, true, OwnershipKind.Unrestricted, ByRefDirection.Ref))], new MemberModifiers { IsStatic = true })
        { DeclaringType = f.Sink };
        var plan = Plan(Declare(token, f.New(1)), Run(f.Call(pair, selection, location)));

        Assert.Equal(LifetimeRelease.Guarded, plan.Release(token));
        Assert.Empty(plan.MarksAfter(chosen));
        var handoffs = plan.MarksAfter(location, atArgument: true);
        Assert.Equal(2, handoffs.Count);
        Assert.Contains(new LifetimeMark(fresh, Owned: false, AtArgument: true), handoffs);
        var handoff = Assert.Single(handoffs, mark => mark.Choice is not null);
        var choice = Assert.IsType<ArgumentChoice>(handoff.Choice);
        Assert.Same(token, handoff.Owner);
        Assert.False(handoff.Owned);
        Assert.Same(choice.Selection, plan.Lifetimes.ArgumentSelectionAt(chosen));
        Assert.Same(choice.Selection, plan.Lifetimes.ArgumentSelectionAt(fresh));
        Assert.Equal(choice.OwnerIndex, choice.Selection.ChoiceAt(chosen));
        Assert.Equal(0, choice.Selection.ChoiceAt(fresh));
    }

    [Theory]
    [InlineData("conversion")]
    [InlineData("switch")]
    [InlineData("ref index")]
    public void AThrowingArgumentKeepsTheEarlierOwnerUntilArgumentEntry(string shape)
    {
        var t = f.Local("t");
        var passed = Ref(t);
        var risky = f.Call(f.Risky);
        var node = HandBuiltModel.Node();
        var array = f.Model.Interner.GetOrCreateConstructedType(f.Model.Type("Array<,>"), [f.Int32]);
        Expression later = shape switch
        {
            "conversion" => new ImplicitConversionExpression(node, risky, f.Int32, []),
            "switch" => new SwitchExpression(node, f.Condition(),
                [new SwitchArm(node, new CatchAllPattern(node, f.Boolean, null), null, risky)], f.Int32),
            _ => new IndexExpression(node, Ref(f.Local("items", array)), risky, f.Int32),
        };
        var pair = shape == "ref index"
            ? new Method("Pair", f.Void, [Owned("t", f.Token), new Parameter("n", f.Int32,
                new ParameterModifier(false, true, OwnershipKind.Unrestricted, ByRefDirection.Ref))],
                new MemberModifiers { IsStatic = true })
            { DeclaringType = f.Sink }
            : f.Pair;
        var plan = Plan(Declare(t, f.New(1)), Run(f.Call(pair, passed, later)));

        Assert.Equal(LifetimeRelease.Guarded, plan.Release(t));
        Assert.Empty(plan.MarksAfter(passed));
        Assert.Empty(plan.MarksAfter(passed, atArgument: true));
        Assert.Empty(plan.MarksAfter(later));
        Assert.Equal([new LifetimeMark(t, Owned: false, AtArgument: true)], plan.MarksAfter(later, atArgument: true));
    }

    [Theory]
    [InlineData("call", true)]
    [InlineData("local", true)]
    [InlineData("type", false)]
    public void AMethodGroupWithAnEvaluatedReceiverSettlesTheHandoff(string receiverKind, bool delaysHandoff)
    {
        var token = f.Local("token");
        var passed = Ref(token);
        var node = HandBuiltModel.Node();
        var type = new FunctionType([], f.Int32);
        var target = new Method("Target", f.Box, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        Expression receiver = receiverKind switch
        {
            "call" => f.Call(target),
            "local" => Ref(f.Local("reader", f.Box)),
            _ => new TypeReferenceExpression(node, f.Box),
        };
        var read = new Method("Read", f.Int32, [], new MemberModifiers { IsStatic = receiverKind == "type" }) { DeclaringType = f.Box };
        var group = new FunctionReferenceExpression(node, receiver, read, type);
        var consume = new Method("Consume", f.Void, [Owned("token", f.Token), new Parameter("read", type)],
            new MemberModifiers { IsStatic = true })
        { DeclaringType = f.Sink };
        var plan = Plan(Declare(token, f.New(1)), Run(f.Call(f.Risky)), Run(f.Call(consume, passed, group)));

        Assert.Equal(LifetimeRelease.Guarded, plan.Release(token));
        if(delaysHandoff)
        {
            Assert.Empty(plan.MarksAfter(passed));
            Assert.Empty(plan.MarksAfter(receiver));
            Assert.Empty(plan.MarksAfter(group));
            Assert.Equal([new LifetimeMark(token, Owned: false, AtArgument: true)], plan.MarksAfter(group, atArgument: true));
        }
        else
        {
            Assert.Equal([new LifetimeMark(token, Owned: false)], plan.MarksAfter(passed));
            Assert.Empty(plan.MarksAfter(group, atArgument: true));
        }
    }

    [Fact]
    public void AConstructedDefaultKeepsTheEarlierOwnerUntilItsFactoryReturns()
    {
        var token = f.Local("token");
        var passed = Ref(token);
        var defaulted = new DefaultExpression(HandBuiltModel.Node(), f.Box);
        var consume = new Method("Consume", f.Void, [Owned("token", f.Token), new Parameter("value", f.Box)],
            new MemberModifiers { IsStatic = true })
        { DeclaringType = f.Sink };
        var plan = Plan(Declare(token, f.New(1)), Run(f.Call(consume, passed, defaulted)));

        Assert.Equal(LifetimeRelease.Guarded, plan.Release(token));
        Assert.Empty(plan.MarksAfter(passed));
        Assert.Equal([new LifetimeMark(token, Owned: false, AtArgument: true)], plan.MarksAfter(defaulted, atArgument: true));
    }

    [Fact]
    public void AnArgumentFollowedByNothingThatThrowsIsHandedOnAtItself()
    {
        var t = f.Local("t");
        var passed = Ref(t);
        var plan = Plan(Declare(t, f.New(1)), Run(f.Call(f.Risky)), Run(f.Call(f.Pair, passed, HandBuiltModel.Literal(f.Int32, 1))));

        Assert.Equal([new LifetimeMark(t, Owned: false)], plan.MarksAfter(passed));
    }

    [Fact]
    public void OfSeveralLaterArgumentsThatMayThrowTheLastSettlesTheHandOff()
    {
        var t = f.Local("t");
        var passed = Ref(t);
        var first = f.Call(f.Risky);
        var last = f.Call(f.Risky);
        var triple = new Method("Triple", f.Void, [new Parameter("t", f.Token), new Parameter("m", f.Int32), new Parameter("n", f.Int32)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var plan = Plan(Declare(t, f.New(1)), Run(f.Call(triple, passed, first, last)));

        Assert.Empty(plan.MarksAfter(passed));
        Assert.Empty(plan.MarksAfter(first));
        Assert.Empty(plan.MarksAfter(first, atArgument: true));
        Assert.Equal([new LifetimeMark(t, Owned: false, AtArgument: true)], plan.MarksAfter(last, atArgument: true));
        Assert.Equal(LifetimeRelease.Guarded, plan.Release(t));
    }

    [Theory]
    [InlineData("break")]
    [InlineData("local function")]
    public void AStatementThatRunsNothingCannotThrowBeforeTheHandOff(string shape)
    {
        var t = f.Local("t");
        Statement between = shape == "break"
            ? f.While(HandBuiltModel.Block(f.If(HandBuiltModel.Block(new BreakStatement()))))
            : new LocalFunctionStatement(f.Function("Inner", HandBuiltModel.Block()), []);
        var plan = Plan(Declare(t, f.New(1)), between, Run(f.Call(f.Take, Ref(t))));

        Assert.Equal(LifetimeRelease.None, plan.Release(t));
    }

    [Fact]
    public void LendingLeavesTheReleaseUnconditional()
    {
        var t = f.Local("t");

        Assert.Equal(LifetimeRelease.AtExit, Plan(Declare(t, f.New(1)), Run(f.Call(f.Lend, Ref(t)))).Release(t));
    }

    [Fact]
    public void AnOwnedConstructorParameterTakesOverTheRelease()
    {
        var t = f.Local("t");
        var h = f.Local("h", f.Holder);
        var plan = Plan(Declare(t, f.New(1)), Declare(h, Construct(f.Holder, Owned("first", f.Token), Ref(t))));

        Assert.Equal([LifetimeRelease.None, LifetimeRelease.AtExit], [plan.Release(t), plan.Release(h)]);
    }

    [Theory]
    [InlineData(OwnershipKind.Frozen, false)]
    [InlineData(OwnershipKind.Borrowed, false)]
    [InlineData(OwnershipKind.Unrestricted, true)]
    public void AConstructorParameterThatOnlyBorrowsLeavesTheReleaseWithTheCaller(OwnershipKind ownership, bool byReference)
    {
        var t = f.Local("t");
        var seen = new Parameter("seen", f.Token, new ParameterModifier(IsReadonly: byReference, IsRef: byReference, ownership));
        var plan = Plan(Declare(t, f.New(1)), Run(Construct(HandBuiltModel.Class("Viewer"), seen, Ref(t))));

        Assert.Equal(LifetimeRelease.AtExit, plan.Release(t));
    }

    [Fact]
    public void AnInitializerStoringIntoALinearFieldHandsTheValueToTheNewObject()
    {
        var t = f.Local("t");
        var h = f.Local("h", f.Holder);
        var stored = new ObjectInitializerAssignment(HandBuiltModel.Node(), f.First.Name, Ref(t), f.Token, member: new FieldResult(f.First, f.Holder, []));
        var made = new NewExpression(HandBuiltModel.Node(), f.Holder, [HandBuiltModel.Literal(f.Int32, 2)], f.Holder.ConstructorsList[0], [stored], [f.Int32]);
        var plan = Plan(Declare(t, f.New(1)), Declare(h, made));

        Assert.Equal([LifetimeRelease.None, LifetimeRelease.AtExit], [plan.Release(t), plan.Release(h)]);
    }

    [Fact]
    public void AConsumedBindingOwesTheFreshValueAssignedToIt()
    {
        var t = f.Local("t");
        var reassignment = Assign(t, f.New(2));
        var plan = Plan(Declare(t, f.New(1)), Run(Drop(t)), Run(reassignment));

        Assert.Equal(LifetimeRelease.Guarded, plan.Release(t));
        Assert.Equal([new LifetimeMark(t, Owned: true)], plan.MarksAfter(reassignment));
    }

    /// <summary>
    /// If the initializer of the second value throws, nothing new is owned and the first is already
    /// gone; the only other throw is the callee's, after the hand-off. So no path owes a release.
    /// </summary>
    [Fact]
    public void AFailedReinitializerCreatesNothingToRelease()
    {
        var t = f.Local("t");
        var plan = Plan(Declare(t, f.New(1)), Run(Drop(t)), Run(Assign(t, f.Call(f.Make))), Run(f.Call(f.Take, Ref(t))));

        Assert.Equal(LifetimeRelease.None, plan.Release(t));
    }

    [Fact]
    public void ALoopLocalHandedOnSomeIterationsIsGuarded()
    {
        var t = f.Local("t");
        var plan = Plan(f.While(HandBuiltModel.Block(Declare(t, f.New(1)), f.If(HandBuiltModel.Block(Run(f.Call(f.Take, Ref(t))))))));

        Assert.Equal(LifetimeRelease.Guarded, plan.Release(t));
    }

    [Fact]
    public void ABreakLeavesTheLoopLocalOwned()
    {
        var t = f.Local("t");
        var plan = Plan(f.While(HandBuiltModel.Block(
            Declare(t, f.New(1)),
            f.If(HandBuiltModel.Block(new BreakStatement())),
            Run(f.Call(f.Take, Ref(t))))));

        Assert.Equal(LifetimeRelease.Guarded, plan.Release(t));
    }

    [Fact]
    public void AnOuterBindingReintroducedEveryIterationIsGuarded()
    {
        var t = f.Local("t");
        var plan = Plan(Declare(t, f.New(0)), f.While(HandBuiltModel.Block(Run(Drop(t)), Run(Assign(t, f.New(1))))));

        Assert.Equal(LifetimeRelease.Guarded, plan.Release(t));
    }

    [Fact]
    public void ALeaseOwnsNothingAndLeavesItsLenderUnconditional()
    {
        var t = f.Local("t");
        var frozen = f.Local("v", ownership: OwnershipKind.Frozen);
        var borrowed = f.Local("b", ownership: OwnershipKind.Borrowed);
        var plan = Plan(Declare(t, f.New(1)), Declare(frozen, Ref(t)), Declare(borrowed, Ref(t)), Run(f.Call(f.Risky)));

        Assert.Equal(
            [LifetimeRelease.AtExit, LifetimeRelease.None, LifetimeRelease.None],
            [plan.Release(t), plan.Release(frozen), plan.Release(borrowed)]);
    }

    [Fact]
    public void ADeclarationNeverAssignedOwesNothing()
    {
        var r = f.Local("r");

        Assert.Equal(LifetimeRelease.None, Plan(Declare(r, null), Run(f.Call(f.Risky))).Release(r));
    }

    /// <summary>
    /// A lambda's body runs when it is called, if ever, so it neither hands on the enclosing local nor
    /// shares its plan -- its own locals are planned on its own graph.
    /// </summary>
    [Fact]
    public void ALambdaPlansItsOwnLocalsAndHandsOnNoneOfTheEnclosingOnes()
    {
        var t = f.Local("t");
        var u = f.Local("u");
        var captured = f.Lambda(HandBuiltModel.Block(Run(f.Call(f.Take, Ref(t))), Declare(u, f.New(2)), f.If(HandBuiltModel.Block(Run(Drop(u))))));
        var plan = Plan(Declare(t, f.New(1)), Run(captured));

        Assert.Equal(LifetimeRelease.AtExit, plan.Release(t));
        Assert.Equal(LifetimeRelease.Guarded, plan.Release(u));
    }

    [Fact]
    public void OnlyAnOwnedLinearTypeIsTracked()
    {
        var task = f.Model.Type("ValueTask<>");
        task.Modifiers = new() { Discipline = SubstructuralDiscipline.Linear };

        Assert.True(LocalLifetimes.IsTracked(f.Token));
        Assert.False(LocalLifetimes.IsTracked(f.Shared));
        Assert.False(LocalLifetimes.IsTracked(f.Once));
        Assert.False(LocalLifetimes.IsTracked(f.Plain));
        Assert.False(LocalLifetimes.IsTracked(f.Model.Interner.GetOrCreateConstructedType(task, [f.Int32])));
    }

    private static NewExpression Construct(ClassType type, Parameter parameter, Expression argument)
    {
        var constructor = new Constructor(type.Name, type, [parameter], default) { DeclaringType = type };
        type.ConstructorsList.Add(constructor);
        return new NewExpression(HandBuiltModel.Node(), type, [argument], constructor, [], [parameter.Type]);
    }

    private static Planned Plan(params Statement[] statements)
    {
        var body = HandBuiltModel.Block(statements);
        return new Planned(LocalLifetimes.Plan(body), body);
    }

    private sealed record Planned(LifetimePlan Lifetimes, Block Body)
    {
        public LifetimeRelease Release(LocalVariable local)
        {
            return Lifetimes.ReleaseOf(BodyWalker.DescendantsAndSelf(Body)
                .OfType<LocalDeclarationStatement>()
                .Single(declaration => ReferenceEquals(declaration.Local, local)));
        }

        public IReadOnlyList<LifetimeMark> MarksAfter(Expression node, bool atArgument = false)
        {
            return Lifetimes.MarksAfter(node, atArgument);
        }
    }
}