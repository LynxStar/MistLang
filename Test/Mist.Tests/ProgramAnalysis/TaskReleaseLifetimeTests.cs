using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// ownership-v3 Requirement 19.1 for tasks over hand-built bodies: every holder of a task, or of an optional or union
/// with a task member, completes it exactly once on every path, as the lifetime plan decides it for a linear value.
/// </summary>
[Trait("Tier", "2")]
public sealed class TaskReleaseLifetimeTests
{
    private readonly LifetimeFragments f = new();

    [Fact]
    public void ATaskHeldToTheEndIsCompletedAtScopeExit()
    {
        var t = f.Local("t", f.Task);
        var body = HandBuiltModel.Block(Declare(t, f.Call(f.Producing(f.Task))));

        Assert.Equal(LifetimeRelease.AtExit, Release(body, t));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ALambdaHoldsALinearTaskItIsHandedAndLeavesARelevantOneToTheCaller(bool linear)
    {
        var j = f.Local("j", linear ? f.ValueTask : f.Task);
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [j], HandBuiltModel.Literal(f.Int32, 0), null, false, f.Model.Interner.GetOrCreateFunctionType([j.Type], f.Int32));

        Assert.Equal(linear ? LifetimeRelease.AtExit : LifetimeRelease.None, LocalLifetimes.Plan(HandBuiltModel.Block(Run(lambda))).ReleaseOf(j));
    }

    [Fact]
    public void AnAwaitOnOneBranchLeavesAGuardedCompletion()
    {
        var t = f.Local("t", f.Task);
        var awaited = Drop(t);
        var body = HandBuiltModel.Block(Declare(t, f.Call(f.Producing(f.Task))), f.If(HandBuiltModel.Block(Run(awaited))));
        var plan = LocalLifetimes.Plan(body);

        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(t));
        Assert.Equal([new LifetimeMark(t, Owned: false)], plan.MarksAfter(((MemberAccessExpression)awaited.Receiver).Receiver));
    }

    [Fact]
    public void AnAwaitOnEveryPathLeavesNothingToComplete()
    {
        var t = f.Local("t", f.ValueTask);
        var body = HandBuiltModel.Block(Declare(t, f.Call(f.Producing(f.ValueTask))), Run(Drop(t)));

        Assert.Equal(LifetimeRelease.None, Release(body, t));
    }

    [Fact]
    public void AnOptionalTaskIsHeldAndCompleted()
    {
        var p = f.Local("p", f.Optional(f.ValueTask));
        var body = HandBuiltModel.Block(Declare(p, f.Call(f.Producing(f.ValueTask))));

        Assert.True(LocalLifetimes.IsHeld(p.Type));
        Assert.Equal(LifetimeRelease.AtExit, Release(body, p));
    }

    [Fact]
    public void AUnionWithATaskMemberIsHeldAndCompleted()
    {
        var u = f.Local("u", new ProgramModel.Model.Types.UnionType([f.Text, f.Task]));
        var body = HandBuiltModel.Block(Declare(u, f.Call(f.Producing(f.Task))));

        Assert.Equal(LifetimeRelease.AtExit, Release(body, u));
    }

    [Fact]
    public void ATaskPassedOnIsCompletedByItsNewHolderNotHere()
    {
        var t = f.Local("t", f.Task);
        var keep = f.Taking("Keep", f.Task);
        var body = HandBuiltModel.Block(Declare(t, f.Call(f.Producing(f.Task))), Run(f.Call(keep, Ref(t))));

        Assert.Equal(LifetimeRelease.None, Release(body, t));
    }

    [Fact]
    public void ATaskParameterIsCompletedByTheCallee()
    {
        var parameter = Owned("t", f.Task, OwnershipKind.Unrestricted);
        var body = HandBuiltModel.Block();
        var method = f.Function("Run", body, parameter);

        Assert.Equal(LifetimeRelease.AtExit, LocalLifetimes.Plan(body, method).ReleaseOf(parameter));
    }

    [Fact]
    public void AWriteOfAHeldTaskCompletesTheOldValue()
    {
        var t = f.Local("t", f.Task);
        var write = Assign(t, f.Call(f.Producing(f.Task)));
        var body = HandBuiltModel.Block(Declare(t, f.Call(f.Producing(f.Task))), Run(write));
        var plan = LocalLifetimes.Plan(body);

        Assert.Equal(t, plan.Replaced(write)?.Owner);
        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(t));
    }

    [Fact]
    public void ASwapOfTwoHeldTasksKeepsBothCompleted()
    {
        var a = f.Local("a", f.Task);
        var b = f.Local("b", f.Task);
        var swap = new SwapExpression(HandBuiltModel.Node(), Ref(a), Ref(b), f.Void);
        var body = HandBuiltModel.Block(Declare(a, f.Call(f.Producing(f.Task))), Declare(b, f.Call(f.Producing(f.Task))), Run(swap));
        var plan = LocalLifetimes.Plan(body);

        Assert.NotEqual(LifetimeRelease.None, plan.ReleaseOf(a));
        Assert.NotEqual(LifetimeRelease.None, plan.ReleaseOf(b));
        Assert.Equal([new LifetimeMark(a, Owned: true), new LifetimeMark(b, Owned: true)], plan.MarksAfter(swap));
    }

    [Fact]
    public void ATakeEmptiesItsSourceAndFillsItsReceiver()
    {
        var optional = f.Optional(f.ValueTask);
        var source = f.Local("source", optional);
        var receiver = f.Local("receiver", optional);
        var take = new ReplaceExpression(HandBuiltModel.Node(), Ref(source), new DefaultExpression(HandBuiltModel.Node(), optional), optional, isTake: true);
        var body = HandBuiltModel.Block(Declare(source, f.Call(f.Producing(f.ValueTask))), Declare(receiver, take));

        Assert.Equal(LifetimeRelease.None, Release(body, source));
        Assert.Equal(LifetimeRelease.AtExit, Release(body, receiver));
    }

    [Fact]
    public void ATaskTakenFromAFieldIsCompletedOnceByItsReceiver()
    {
        var optional = f.Optional(f.ValueTask);
        var pending = new Field("Pending", optional, OwnershipKind.Unrestricted, default) { DeclaringType = f.Holder };
        f.Holder.FieldsList.Add(pending);
        var receiver = f.Local("p", optional, OwnershipKind.Owned);
        var take = new ReplaceExpression(HandBuiltModel.Node(), Ref(pending), new DefaultExpression(HandBuiltModel.Node(), optional), optional, isTake: true);
        var body = HandBuiltModel.Block(Declare(receiver, take));

        Assert.Equal(LifetimeRelease.AtExit, Release(body, receiver));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASplitTaskTargetIsHeldAndCompletedOnce(bool awaited)
    {
        var expected = awaited ? LifetimeRelease.None : LifetimeRelease.AtExit;
        var t = f.Local("t", f.Task);
        var n = f.Local("n", f.Int32);
        var split = new TupleDeconstructionStatement([t, n], f.Tuple(f.Call(f.Producing(f.Task)), HandBuiltModel.Literal(f.Int32, 1)));
        Statement[] after = awaited ? [Run(Drop(t))] : [];
        var body = HandBuiltModel.Block([split, .. after]);
        var plan = LocalLifetimes.Plan(body);

        Assert.True(plan.Covers(t));
        Assert.Equal(expected, plan.ReleaseOf(t));
    }

    [Fact]
    public void ACallOfAnOwnedThisMemberEndsTheReceiversLifetime()
    {
        var t = f.Local("t");
        var body = HandBuiltModel.Block(Declare(t, f.New(3)), Run(Invoke(t, f.Spending())));

        Assert.Equal(LifetimeRelease.None, Release(body, t));
    }

    [Fact]
    public void ACallOfAnOwnedThisMemberOnOneBranchGuardsTheReceiversDrop()
    {
        var t = f.Local("t");
        var body = HandBuiltModel.Block(Declare(t, f.New(3)), f.If(HandBuiltModel.Block(Run(Invoke(t, f.Spending())))));

        Assert.Equal(LifetimeRelease.Guarded, Release(body, t));
    }

    [Fact]
    public void ACallOfABorrowingMemberKeepsTheReceiversDrop()
    {
        var t = f.Local("t");
        var look = new Method("Look", f.Void, [], default) { DeclaringType = f.Token, DeclaredThisTier = ThisTier.Borrowed };
        var body = HandBuiltModel.Block(Declare(t, f.New(3)), Run(Invoke(t, look)));

        Assert.Equal(LifetimeRelease.AtExit, Release(body, t));
    }

    [Fact]
    public void AMovingPatternTakesAnOptionalTasksPayloadSoTheOptionalIsNotCompletedThere()
    {
        var p = f.Local("p", f.Optional(f.ValueTask));
        var v = f.Local("v", f.ValueTask);
        var body = HandBuiltModel.Block(Declare(p, f.Call(f.Producing(f.ValueTask))), When(f.Moving(Ref(p), v), HandBuiltModel.Block()));
        var plan = LocalLifetimes.Plan(body);

        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(v));
        Assert.Same(p, plan.Taken[v].Holder);
        Assert.Equal(LifetimeRelease.Guarded, Release(body, p));
    }

    [Theory]
    [InlineData(false, "AtExit")]
    [InlineData(true, "None")]
    public void ARelevantTaskPassedThroughADelegateStaysCompletedHereAndALinearOneMoves(bool linear, string expected)
    {
        var task = linear ? f.ValueTask : f.Task;
        var t = f.Local("t", task);
        var invoke = new Method("Invoke", f.Int32, [new Parameter("x", task)], default);
        var call = new InvocationExpression(HandBuiltModel.Node(), Ref(f.Local("fn", f.Int32)), [Ref(t)], f.Int32, method: null, [task]) { InvokeMethod = invoke };
        var body = HandBuiltModel.Block(Declare(t, f.Call(f.Producing(task))), Run(call));

        Assert.Equal(Enum.Parse<LifetimeRelease>(expected), Release(body, t));
    }

    [Theory]
    [InlineData(false, "AtExit")]
    [InlineData(true, "None")]
    public void ALinearParameterPassedToTheChainedConstructorIsNotReleasedByTheDerivedOne(bool chained, string expected)
    {
        var a = Tiered("a", f.Token);
        var inherited = new Constructor("Token", f.Token, [Tiered("t", f.Token)], default) { DeclaringType = f.Token };
        var body = HandBuiltModel.Block();
        var constructor = new Constructor("Token", f.Token, [a], default)
        {
            DeclaringType = f.Token,
            Body = body,
            ChainKind = chained ? ConstructorChainKind.Base : ConstructorChainKind.None,
            ChainedConstructor = chained ? inherited : null,
        };
        if(chained)
        {
            constructor.ChainArgumentsList.Add(Ref(a));
        }

        Assert.Equal(Enum.Parse<LifetimeRelease>(expected), LocalLifetimes.Plan(body, constructor).ReleaseOf(a));
    }

    [Fact]
    public void ADeconstructingWriteOfTwoHeldTasksLeavesBothHeld()
    {
        var a = f.Local("a", f.Task);
        var b = f.Local("b", f.Task);
        var write = new AssignmentExpression(HandBuiltModel.Node(), f.Tuple(Ref(a), Ref(b)), f.Tuple(f.Call(f.Producing(f.Task)), f.Call(f.Producing(f.Task))), f.Void);
        var body = HandBuiltModel.Block(Declare(a, null), Declare(b, null), Run(write));
        var plan = LocalLifetimes.Plan(body);

        Assert.Equal([new LifetimeMark(a, Owned: true), new LifetimeMark(b, Owned: true)], plan.MarksAfter(write));
        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(a));
        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(b));
    }

    private static LifetimeRelease Release(Block body, LocalVariable local)
    {
        return LocalLifetimes.Plan(body).ReleaseOf(BodyWalker.DescendantsAndSelf(body)
            .OfType<LocalDeclarationStatement>()
            .Single(declaration => ReferenceEquals(declaration.Local, local)));
    }
}