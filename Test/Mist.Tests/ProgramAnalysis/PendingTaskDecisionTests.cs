using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;
using static Mist.Tests.Helpers.PendingTaskFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// The decisions ownership-v3 Requirement 12.2 rests on: which expressions produce a task that may still run
/// (<see cref="Producers"/>), where that task is held until it completes (<see cref="TaskHomes"/>), and what it holds
/// meanwhile (<see cref="PendingLoans"/>).
/// </summary>
[Trait("Tier", "1")]
public sealed class PendingTaskDecisionTests
{
    private readonly PendingTaskFragments f = new();
    private readonly LocalVariable e;

    public PendingTaskDecisionTests()
    {
        e = Local("e", f.Owned.Engine, infers: true);
    }

    [Theory]
    [InlineData("async member", true)]
    [InlineData("sync member answering a task", false)]
    [InlineData("abstract slot answering a task", true)]
    [InlineData("async member answering no task", false)]
    [InlineData("lift", true)]
    [InlineData("async block", true)]
    [InlineData("suppression", false)]
    [InlineData("await", false)]
    public void AProducerIsWhatMayLeaveATaskRunning(string kind, bool produces)
    {
        var call = Invoke(f.Work, inAsync: true, Ref(e));
        Expression expression = kind switch
        {
            "async member" => call,
            "sync member answering a task" => Invoke(Static("Make", f.Task), inAsync: true),
            "abstract slot answering a task" => Invoke(new Method("Run", f.Task, [], default) { DeclaringType = new AbstractType("Runner", "Probe", new Scope(null), null, null) }, inAsync: true),
            "async member answering no task" => Invoke(new Method("Sum", f.Owned.Int32, [], new MemberModifiers { IsAsync = true }), inAsync: true),
            "lift" => new AsyncExpression(HandBuiltModel.Node(), Ref(e), f.Task, isLift: true),
            "async block" => new AsyncBlockExpression(HandBuiltModel.Node(), HandBuiltModel.Block(), f.Task, isValueTask: false),
            "suppression" => new AsyncExpression(HandBuiltModel.Node(), call, f.Task, isLift: false),
            _ => f.Await(call),
        };

        Assert.Equal(produces, Producers.Is(expression));
    }

    [Fact]
    public void AnAwaitedTaskCompletesAtItsAwait()
    {
        var call = Invoke(f.Work, inAsync: true, Ref(e));
        var awaited = f.Await(call);

        Assert.Equal(new TaskHome(TaskHomeKind.Now, awaited), Home(call, Run(awaited)));
    }

    [Fact]
    public void ASyncContextSettlesATaskItDoesNotAwait()
    {
        var call = Invoke(f.Work, inAsync: false, Ref(e));

        Assert.Equal(new TaskHome(TaskHomeKind.Now, call), Home(call, Declare(Local("t", f.Task), call)));
    }

    [Fact]
    public void ASuppressionInASyncContextLeavesTheTaskToItsHolder()
    {
        var call = Invoke(f.Work, inAsync: false, Ref(e));
        var t = Local("t", f.Task);
        var declaration = Declare(t, new AsyncExpression(HandBuiltModel.Node(), call, f.Task, isLift: false));

        Assert.Equal(new TaskHome(TaskHomeKind.Holder, declaration, t), Home(call, declaration));
    }

    [Fact]
    public void ALocalHoldsTheTaskItIsAssigned()
    {
        var call = Invoke(f.Work, inAsync: true, Ref(e));
        var t = Local("t", f.Task);
        var assignment = Assign(Ref(t), call);

        Assert.Equal(new TaskHome(TaskHomeKind.Holder, assignment, t), Home(call, Run(assignment)));
    }

    [Fact]
    public void ASplitTargetHoldsItsElement()
    {
        var call = Invoke(f.Work, inAsync: true, Ref(e));
        var t = Local("t", f.Task);
        var split = new TupleDeconstructionStatement([Local("n", f.Owned.Int32), t], Literal(Tuple(f.Owned.Int32, f.Task), new LiteralExpression(HandBuiltModel.Node(), 1, f.Owned.Int32), call));

        Assert.Equal(new TaskHome(TaskHomeKind.Holder, new TaskSplit(split, 1), t), Home(call, split));
    }

    [Fact]
    public void ADiscardedTaskIsAwaitedAtTheEndOfItsBlock()
    {
        var call = Invoke(f.Work, inAsync: true, Ref(e));
        var block = HandBuiltModel.Block(Run(call));

        Assert.Equal(new TaskHome(TaskHomeKind.Block, block), TaskHomes.Of(call, OwnershipAnalyzer.Parents(block)));
    }

    [Fact]
    public void AnElementOfAnAwaitedWhenAllCompletesAtThatAwait()
    {
        var call = Invoke(f.Work, inAsync: true, Ref(e));
        var whenAll = Invoke(new Method("WhenAll", f.Task, [Tiered("tasks", f.Owned.Int32, OwnershipKind.Unrestricted)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Definition },
            inAsync: true, new ArrayLiteralExpression(HandBuiltModel.Node(), f.Task, [call], f.Owned.Int32));
        var awaited = f.Await(whenAll);

        Assert.Equal(new TaskHome(TaskHomeKind.Now, awaited), Home(call, Run(awaited)));
    }

    [Theory]
    [InlineData("return")]
    [InlineData("argument")]
    [InlineData("WhenAny element")]
    [InlineData("local of a type that is no task")]
    public void ATaskAnywhereElseEscapes(string where)
    {
        var call = Invoke(f.Work, inAsync: true, Ref(e));
        var keep = Async("Keep", f.Task, Tiered("t", f.Task, OwnershipKind.Unrestricted));
        var whenAny = new Method("WhenAny", f.Task, [Tiered("tasks", f.Owned.Int32, OwnershipKind.Unrestricted)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Definition };
        Statement statement = where switch
        {
            "return" => new ReturnStatement(call, f.Task),
            "argument" => Run(Invoke(keep, inAsync: true, call)),
            "WhenAny element" => Run(f.Await(Invoke(whenAny, inAsync: true, new ArrayLiteralExpression(HandBuiltModel.Node(), f.Task, [call], f.Owned.Int32)))),
            _ => Declare(Local("o", f.Owned.Int32), call),
        };

        Assert.Equal(TaskHomeKind.Escapes, Home(call, statement).Kind);
    }

    [Theory]
    [InlineData("Borrow", "Engine", "Borrowed")]
    [InlineData("Write", "Engine", "Borrowed")]
    [InlineData("SlotBorrow", "Engine", "Borrowed")]
    [InlineData("Freeze", "Engine", "Frozen")]
    [InlineData("View", "Engine", "Copied")]
    [InlineData("View", "Vec2", "Frozen")]
    [InlineData("Move", "Engine", null)]
    [InlineData("Read", "Engine", null)]
    public void APendingLoanKeepsTheLenderAtTheStrengthOfItsLend(string action, string type, string? kind)
    {
        IMistType lender = type == "Vec2" ? f.Owned.Vec2 : f.Owned.Engine;

        Assert.Equal(kind, PendingLoans.Kind(Enum.Parse<OwnershipFlow.Action>(action), lender)?.ToString());
    }

    [Fact]
    public void AnAsyncCallHoldsWhatItsArgumentsLend()
    {
        var argument = Ref(e);
        var lent = Assert.Single(PendingLoans.Operands(Invoke(f.Work, inAsync: true, argument), new ThisTiers()));

        Assert.Same(argument, lent.Operand);
        Assert.Equal(OwnershipFlow.Lease.Borrowed, lent.Kind);
    }

    [Fact]
    public void ABareAsyncCallHoldsTheThisItLends()
    {
        var spin = new Method("Spin", f.Task, [], new MemberModifiers { IsAsync = true }) { DeclaringType = f.Owned.Engine, DeclaredThisTier = ThisTier.Borrowed };
        var bare = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), spin), [], f.Task, spin, []) { InAsyncContext = true };

        Assert.Equal([new PendingOperand(null, OwnershipFlow.Lease.Borrowed)], PendingLoans.Operands(bare, new ThisTiers()));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void ABareCallOfAnAsyncLocalFunctionHoldsTheThisItsBodyReaches(bool reaches, bool holds)
    {
        var body = HandBuiltModel.Block(new ReturnStatement(reaches ? Read(f.Owned.Rpm) : HandBuiltModel.Literal(f.Owned.Int32, 1L), f.Owned.Int32));
        var local = new Method("L", f.Task, [], new MemberModifiers { IsAsync = true }) { Body = body, DeclaredThisTier = ThisTier.Borrowed };
        var bare = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), local), [], f.Task, local, []) { InAsyncContext = true };

        IReadOnlyList<PendingOperand> expected = holds ? [new PendingOperand(null, OwnershipFlow.Lease.Borrowed)] : [];
        Assert.Equal(expected, PendingLoans.Operands(bare, new ThisTiers(), f.Owned.Engine));
        Assert.Empty(PendingLoans.Operands(bare, new ThisTiers(), f.Owned.Counter));
    }

    [Theory]
    [InlineData(true, 2)]
    [InlineData(false, 0)]
    public void AnAsyncBlockHoldsWhatItsAsyncCallsLendOnlyWhenTheirTasksCompleteInsideIt(bool discarded, int held)
    {
        Statement lending()
        {
            var call = Invoke(f.Work, inAsync: true, Ref(e));
            return discarded ? Run(call) : new ReturnStatement(call, f.Task);
        }

        var block = new AsyncBlockExpression(HandBuiltModel.Node(), HandBuiltModel.Block(lending(), lending()), f.Task, isValueTask: false);

        Assert.Equal(held, PendingLoans.Operands(block, new ThisTiers()).Count);
    }

    [Fact]
    public void ACallThatLeavesNoTaskRunningHoldsNothing()
    {
        var sync = Static("Look", f.Task, Tiered("e", f.Owned.Engine, OwnershipKind.Borrowed));

        Assert.Empty(PendingLoans.Operands(Invoke(sync, inAsync: true, Ref(e)), new ThisTiers()));
        Assert.Empty(PendingLoans.Operands(new AsyncExpression(HandBuiltModel.Node(), Ref(e), f.Task, isLift: true), new ThisTiers()));
    }

    private static TaskHome Home(Expression task, Statement statement)
    {
        return TaskHomes.Of(task, OwnershipAnalyzer.Parents(HandBuiltModel.Block(statement)));
    }
}