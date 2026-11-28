using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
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
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// Ownership-v3 Requirement 12.2 over hand-built bodies: a lease passed to an async member lasts until its task is awaited,
/// wherever the task is held, and a task that still holds one may not leave the body's view or outlive a lender as a
/// linear task. Each program reports once.
/// </summary>
[Trait("Tier", "2")]
public sealed class PendingLeaseFlowTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly ClassType definition;
    private readonly Method drop;
    private readonly IMistType task;
    private readonly Method work;
    private readonly Method peek;
    private readonly Method view;
    private readonly Method idle;
    private readonly Method keep;
    private readonly Method lend;
    private readonly LocalVariable e;

    public PendingLeaseFlowTests()
    {
        definition = f.Model.Type("Task<>");
        definition.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant, IsIntrinsic = true };
        drop = new Method("Drop", f.Int32, [], new MemberModifiers { IsIntrinsic = true }) { DeclaringType = definition };
        definition.MethodsList.Add(drop);
        task = f.Model.Interner.GetOrCreateConstructedType(definition, [f.Int32]);
        work = Async("Work", task, Tiered("e", f.Engine, OwnershipKind.Borrowed));
        peek = Async("Peek", task, Tiered("e", f.Engine, OwnershipKind.Frozen));
        view = Async("View", task, new Parameter("e", f.Engine, new ParameterModifier(IsReadonly: true, IsRef: true, OwnershipKind.Unrestricted)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(41) });
        idle = Async("Idle", task);
        keep = Async("Keep", task, Tiered("t", task, OwnershipKind.Unrestricted));
        lend = Static("Lend", f.Void, Tiered("e", f.Engine, OwnershipKind.Borrowed));
        e = Local("e", f.Engine, infers: true);
    }

    [Fact]
    public void ALenderIsLentUntilItsTaskIsAwaited()
    {
        var t = Local("t", task);

        AssertLeaseAt37(Flow(Declare(e, New(f.Engine)), Declare(t, Pass(work, Ref(e))), Run(CallOn(Ref(e, 37), f.Rev, 37)), Run(Await(Ref(t)))));
    }

    [Fact]
    public void AnAwaitEndsTheLease()
    {
        var t = Local("t", task);

        Assert.Empty(Flow(Declare(e, New(f.Engine)), Declare(t, Pass(work, Ref(e))), Run(Await(Ref(t))), Run(CallOn(Ref(e), f.Rev))));
    }

    [Fact]
    public void AnAwaitOnOneBranchLeavesTheLenderLentAfterIt()
    {
        var t = Local("t", task);
        var branch = new IfStatement(Ref(Local("c", f.Int32)), HandBuiltModel.Block(Run(Await(Ref(t)))), null);

        AssertLeaseAt37(Flow(Declare(e, New(f.Engine)), Declare(t, Pass(work, Ref(e))), branch, Run(CallOn(Ref(e, 37), f.Rev, 37))));
    }

    [Fact]
    public void ADiscardedTaskHoldsItsLeaseToTheEndOfItsBlock()
    {
        AssertLeaseAt37(Flow(Declare(e, New(f.Engine)), Run(Pass(work, Ref(e))), Run(CallOn(Ref(e, 37), f.Rev, 37))));
    }

    [Fact]
    public void ALenderPassedOnWhileLentIsReportedOnce()
    {
        var t = Local("t", task);

        AssertLeaseAt37(Flow(Declare(e, New(f.Engine)), Declare(t, Pass(work, Ref(e))), Run(Pass(lend, Ref(e, 37))), Run(Await(Ref(t)))));
    }

    [Fact]
    public void TwoTasksAwaitedTogetherCannotBothBorrowOneLender()
    {
        var whenAll = new Method("WhenAll", task, [Tiered("tasks", f.Int32, OwnershipKind.Unrestricted)], new MemberModifiers { IsStatic = true, IsIntrinsic = true })
        {
            DeclaringType = definition,
        };
        var both = new ArrayLiteralExpression(HandBuiltModel.Node(), task, [Pass(work, Ref(e)), Pass(work, Ref(e, 37))], f.Int32);

        AssertLeaseAt37(Flow(Declare(e, New(f.Engine)), Run(Await(Pass(whenAll, both)))));
    }

    [Fact]
    public void ASyncContextSettlesTheTaskAtTheCall()
    {
        var t = Local("t", task);

        Assert.Empty(Flow(Declare(e, New(f.Engine)), Declare(t, Pass(work, inAsync: false, Ref(e))), Run(CallOn(Ref(e), f.Rev))));
    }

    [Fact]
    public void AFrozenLenderMayBeReadButNotChangedWhilePending()
    {
        var t = Local("t", task);
        var found = Flow(Declare(e, New(f.Engine)), Declare(t, Pass(peek, Ref(e))), Run(Access(Ref(e), f.Rpm)), Run(CallOn(Ref(e, 37), f.Rev, 37)), Run(Await(Ref(t))));

        AssertLeaseAt37(found);
        Assert.Contains("frozen", found[0].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AViewedClassLenderIsCopiedSoItsWriteIsRefused()
    {
        var t = Local("t", task);
        var found = Flow(Declare(e, New(f.Engine)), Declare(t, Pass(view, Ref(e))), Run(Access(Ref(e), f.Rpm)), Run(CallOn(Ref(e, 37), f.Rev, 37)), Run(Await(Ref(t))));

        AssertLeaseAt37(found);
        Assert.Contains("readonly ref", found[0].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AMovedTaskTakesItsLeaseAlong()
    {
        var t = Local("t", task);
        var u = Local("u", task);

        Assert.Empty(Flow(Declare(e, New(f.Engine)), Declare(t, Pass(work, Ref(e))), Declare(u, Ref(t)), Run(Await(Ref(u))), Run(CallOn(Ref(e), f.Rev))));
    }

    [Fact]
    public void ASwapOfTwoTasksSwapsTheirLeases()
    {
        var a = Local("a", task);
        var b = Local("b", task);
        var swap = new SwapExpression(HandBuiltModel.Node(), Ref(a), Ref(b), f.Void);

        AssertLeaseAt37(Flow(
            Declare(e, New(f.Engine)), Declare(a, Pass(work, Ref(e))), Declare(b, Pass(idle)), Run(swap), Run(Await(Ref(a))), Run(CallOn(Ref(e, 37), f.Rev, 37)),
            Run(Await(Ref(b)))));
    }

    [Fact]
    public void ATaskStillHoldingALeaseCannotBePassedOn()
    {
        var t = Local("t", task);

        AssertEscapeAt37(Flow(Declare(e, New(f.Engine)), Declare(t, Pass(work, Ref(e))), Run(Await(Pass(keep, Ref(t, 37))))), "pass");
    }

    [Theory]
    [InlineData("passed on", "MIST0601")]
    [InlineData("awaited", null)]
    public void TheLenderOfATaskThatLeavesIsNotReportedAgain(string fate, string? expected)
    {
        var t = Local("t", task);
        Statement leaves = fate == "passed on" ? Run(Await(Pass(keep, Ref(t)))) : Run(Await(Ref(t)));

        var found = Flow(Declare(e, New(f.Engine)), Declare(t, Pass(work, Ref(e))), leaves, Run(CallOn(Ref(e), f.Rev)));

        Assert.Equal(expected, found.SingleOrDefault()?.Number.Value);
    }

    [Fact]
    public void ATaskStillHoldingALeaseCannotBeReturned()
    {
        AssertEscapeAt37(Flow(Declare(e, New(f.Engine)), new ReturnStatement(Pass(work, 37, Ref(e)), task)), "return");
    }

    [Fact]
    public void ATaskHoldingNoLeaseGoesAnywhere()
    {
        var t = Local("t", task);

        Assert.Empty(Flow(Declare(t, Pass(idle)), Run(Await(Pass(keep, Ref(t))))));
    }

    [Fact]
    public void ALinearTaskThatOutlivesItsLenderIsRefused()
    {
        var valueTask = ValueTask();
        var worker = new AbstractType("Worker", "Probe", new Scope(null), null, null);
        var slot = new Method("Work", valueTask, [Tiered("e", f.Engine, OwnershipKind.Borrowed)], DeclarationFragments.Public with { IsStatic = true }) { DeclaringType = worker };
        var t = new LocalVariable("t", valueTask) { DeclarationNode = HandBuiltModel.Node(37) };
        var inner = Local("e", f.Engine, infers: true);
        var nested = HandBuiltModel.Block(Declare(inner, New(f.Engine)), Run(Assign(Ref(t), Pass(slot, Ref(inner)))));

        var found = Assert.Single(Flow(Declare(t, Pass(slot, New(f.Engine))), nested));
        Assert.Equal("MIST0602", found.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(found.Location).Offset);
    }

    [Fact]
    public void ARelevantTaskThatOutlivesItsLenderIsCompletedThereInstead()
    {
        var t = Local("t", task);
        var inner = Local("e", f.Engine, infers: true);
        var nested = HandBuiltModel.Block(Declare(inner, New(f.Engine)), Run(Assign(Ref(t), Pass(work, Ref(inner)))));

        Assert.Empty(Flow(Declare(t, Pass(idle)), nested, Run(Await(Ref(t)))));
    }

    [Fact]
    public void AClosureCannotReplaceATaskThatStillHoldsALease()
    {
        var t = Local("t", task);
        var replaces = new LambdaExpression(HandBuiltModel.Node(), [], null, HandBuiltModel.Block(Run(Assign(Ref(t, 37), Pass(idle)))), false, Function(f.Void));

        AssertEscapeAt37(Flow(Declare(e, New(f.Engine)), Declare(t, Pass(work, Ref(e))), Declare(Local("a", replaces.Type), replaces), Run(Await(Ref(t)))), "replace");
    }

    [Fact]
    public void AClosureCannotStoreALendingTaskInAnOuterHolder()
    {
        var t = Local("t", task);
        var inner = Local("x", f.Engine, infers: true);
        var stores = new LambdaExpression(HandBuiltModel.Node(), [], null, HandBuiltModel.Block(Declare(inner, New(f.Engine)), Run(Assign(Ref(t), Pass(work, 37, Ref(inner))))), false, Function(f.Void));

        AssertEscapeAt37(Flow(Declare(t, Pass(idle)), Declare(Local("a", stores.Type), stores), Run(Await(Ref(t)))), "store");
    }

    [Fact]
    public void AClosureCannotReturnATaskThatStillHoldsALease()
    {
        var t = Local("t", task);
        var returns = new LambdaExpression(HandBuiltModel.Node(), [], Ref(t, 37), null, false, Function(task));

        AssertEscapeAt37(Flow(Declare(e, New(f.Engine)), Declare(t, Pass(work, Ref(e))), Declare(Local("g", returns.Type), returns), Run(Await(Ref(t)))), "return");
    }

    [Fact]
    public void AClosureThatAwaitsAPendingTaskLeavesItsHolderInPlace()
    {
        var t = Local("t", task);
        var u = Local("u", task);
        var awaits = new AsyncBlockExpression(HandBuiltModel.Node(), HandBuiltModel.Block(new ReturnStatement(Await(Ref(t)), f.Int32)), task, isValueTask: false);

        Assert.Empty(Flow(Declare(e, New(f.Engine)), Declare(t, Pass(work, Ref(e))), Declare(u, awaits), Run(Await(Ref(u)))));
    }

    [Fact]
    public void ATaskThatStillHoldsALeaseCannotBeStoredInAField()
    {
        var holder = Class("Holder", default);
        var pending = Hold(holder, "Pending", task);
        var h = Local("h", holder);

        AssertEscapeAt37(Flow(Declare(e, New(f.Engine)), Declare(h, New(holder)), Run(Assign(Access(Ref(h), pending), Pass(work, 37, Ref(e))))), "store");
    }

    [Fact]
    public void ATaskThatStillHoldsALeaseCannotBePassedToADelegate()
    {
        var t = Local("t", task);
        var sink = Local("sink", f.Model.Interner.GetOrCreateFunctionType([task], f.Int32, false));
        var handed = new InvocationExpression(HandBuiltModel.Node(), Ref(sink), [Ref(t, 37)], f.Int32, null, [task]) { InAsyncContext = true };

        AssertEscapeAt37(Flow(Declare(e, New(f.Engine)), Declare(t, Pass(work, Ref(e))), Run(handed)), "pass");
    }

    [Fact]
    public void ABareAsyncCallLendsThisUntilItsTaskIsAwaited()
    {
        var spin = new Method("Spin", task, [], DeclarationFragments.Public with { IsAsync = true }) { DeclaringType = f.Engine, DeclaredThisTier = ThisTier.Borrowed };
        var t = Local("t", task);

        AssertLeaseAt37(FlowOnThis(Declare(t, Bare(spin)), Run(Bare(f.Rev, 37)), Run(Await(Ref(t)))));
    }

    [Fact]
    public void AnAsyncLocalFunctionThatReadsThisLendsItUntilItsTaskIsAwaited()
    {
        var reads = new Method("L", task, [], new MemberModifiers { IsAsync = true }) { Body = HandBuiltModel.Block(new ReturnStatement(Read(f.Rpm), f.Int32)) };
        var t = Local("t", task);

        var found = FlowOnThis(new LocalFunctionStatement(reads, []), Declare(t, Bare(reads)), Run(Bare(f.Rev, 37)), Run(Await(Ref(t))));

        AssertLeaseAt37(found);
        Assert.Contains("'this'", found[0].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AWriteOfALentValuesHolderIsRefusedWhileTheTaskIsPending()
    {
        var r = Local("r", f.Rig, infers: true);
        var t = Local("t", task);

        var found = Assert.Single(Flow(Declare(r, New(f.Rig)), Declare(t, Pass(peek, Access(Ref(r), f.First))), Run(Assign(Ref(r, 37), New(f.Rig))), Run(Await(Ref(t)))));

        Assert.Equal(37, Assert.IsType<SourceRange>(found.Location).Offset);
    }

    [Fact]
    public void ALenderFrozenByAPendingTaskLendsNoSlot()
    {
        var rotate = Static("Rotate", f.Void, new Parameter("s", f.Engine, new ParameterModifier(IsReadonly: false, IsRef: true, OwnershipKind.Borrowed)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(41) });
        var t = Local("t", task);
        var lends = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), rotate), [Ref(e, 37)], f.Void, rotate, [f.Engine]) { WrittenRef = [true] };

        AssertLeaseAt37(Flow(Declare(e, New(f.Engine)), Declare(t, Pass(peek, Ref(e))), Run(lends), Run(Await(Ref(t)))));
    }

    [Fact]
    public void ASplitTaskHolderKeepsTheLease()
    {
        var t = Local("t", task);
        var n = Local("n", f.Int32);
        var split = new TupleDeconstructionStatement([t, n], Literal(Tuple(task, f.Int32), Pass(work, Ref(e)), HandBuiltModel.Literal(f.Int32, 1L)));

        AssertLeaseAt37(Flow(Declare(e, New(f.Engine)), split, Run(CallOn(Ref(e, 37), f.Rev, 37)), Run(Await(Ref(t)))));
    }

    [Fact]
    public void LeasesJoinedFromTwoBranchesAreReportedOncePerUse()
    {
        var t = Local("t", task);
        var branch = new IfStatement(Ref(Local("c", f.Int32)), HandBuiltModel.Block(Run(Assign(Ref(t), Pass(peek, Ref(e))))), HandBuiltModel.Block(Run(Assign(Ref(t), Pass(work, Ref(e))))));

        AssertLeaseAt37(Flow(Declare(e, New(f.Engine)), Declare(t, null), branch, Run(CallOn(Ref(e, 37), f.Rev, 37)), Run(Await(Ref(t)))));
    }

    [Fact]
    public void AWriteOfTheHolderCompletesTheTaskAndEndsItsLease()
    {
        var t = Local("t", task);

        Assert.Empty(Flow(Declare(e, New(f.Engine)), Declare(t, Pass(work, Ref(e))), Run(Assign(Ref(t), Pass(idle))), Run(CallOn(Ref(e), f.Rev)), Run(Await(Ref(t)))));
    }

    [Fact]
    public void ALinearTaskAwaitedBeforeItsLenderEndsIsAdmitted()
    {
        var valueTask = ValueTask();
        var worker = new AbstractType("Worker", "Probe", new Scope(null), null, null);
        var slot = new Method("Work", valueTask, [Tiered("e", f.Engine, OwnershipKind.Borrowed)], DeclarationFragments.Public with { IsStatic = true }) { DeclaringType = worker };
        var t = new LocalVariable("t", valueTask) { DeclarationNode = HandBuiltModel.Node(37) };
        var inner = Local("e", f.Engine, infers: true);
        var nested = HandBuiltModel.Block(Declare(inner, New(f.Engine)), Run(Assign(Ref(t), Pass(slot, Ref(inner)))), Run(Await(Ref(t))));

        Assert.Empty(Flow(Declare(t, Pass(slot, New(f.Engine))), Run(Await(Ref(t))), nested));
    }

    [Fact]
    public void ALenderCapturedByATaskBodyIsLeftToTheCaptureRule()
    {
        var b = Local("b", f.Engine, infers: true);
        var block = new AsyncBlockExpression(HandBuiltModel.Node(), HandBuiltModel.Block(new ReturnStatement(Pass(work, Ref(b)), task)), f.Model.Interner.GetOrCreateConstructedType(definition, [task]), isValueTask: false);

        Assert.Empty(Flow(Declare(b, New(f.Engine)), Declare(Local("x", block.Type), block)));
    }

    [Fact]
    public void ATaskInAPositionOfTheWrongTypeIsLeftToTheTypeRule()
    {
        Assert.Empty(Flow(Declare(e, New(f.Engine)), Declare(Local("x", f.Int32), Pass(work, Ref(e))), Run(CallOn(Ref(e), f.Rev))));
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, "MIST0229")]
    public void AMovingPatternTakesALendingTaskWithItsLoans(bool lenderUsedFirst, string? expected)
    {
        var valueTask = ValueTask();
        var worker = new AbstractType("Worker", "Probe", new Scope(null), null, null);
        var slot = new Method("Work", valueTask, [Tiered("e", f.Engine, OwnershipKind.Borrowed)], DeclarationFragments.Public with { IsStatic = true }) { DeclaringType = worker, ReturnOwnership = OwnershipKind.Owned };
        var t = Local("t", valueTask, infers: true);
        var u = Local("u", valueTask, OwnershipKind.Owned);
        var test = new IsPatternExpression(HandBuiltModel.Node(), Ref(t), new TypeTestPattern(HandBuiltModel.Node(), valueTask, u) { MovesScrutinee = true }, f.Model.Type("Boolean"));
        Statement used = Run(CallOn(Ref(e, 37), f.Rev, 37));
        Statement awaited = Run(Await(Ref(u)));
        var branch = new IfStatement(test, HandBuiltModel.Block(lenderUsedFirst ? [used, awaited] : [awaited, used]), null);

        var found = Flow(Declare(e, New(f.Engine)), Declare(t, Pass(slot, Ref(e))), branch);

        Assert.Equal(expected is null ? [] : [expected], found.Select(diagnostic => diagnostic.Number.Value));
    }

    [Fact]
    public void ATypeTestThatOnlyLendsATaskLeavesItsLoansWithItsHolder()
    {
        var t = Local("t", task);
        var test = new IsPatternExpression(HandBuiltModel.Node(), Ref(t), new TypeTestPattern(HandBuiltModel.Node(), task, Local("u", task)), f.Model.Type("Boolean"));

        Assert.Empty(Flow(Declare(e, New(f.Engine)), Declare(t, Pass(work, Ref(e))), new IfStatement(test, HandBuiltModel.Block(), null), Run(Await(Ref(t))), Run(CallOn(Ref(e), f.Rev))));
    }

    [Theory]
    [InlineData("an is-pattern variable", false)]
    [InlineData("an is-pattern variable", true)]
    [InlineData("a switch-expression arm variable", false)]
    [InlineData("a switch-expression arm variable", true)]
    [InlineData("a declared frozen lease", false)]
    [InlineData("a declared frozen lease", true)]
    [InlineData("a readonly ref local", false)]
    [InlineData("a readonly ref local", true)]
    public void ALoanHandedToATaskThroughAnAliasIsALoanOfItsRootUntilTheTaskIsAwaited(string alias, bool awaited)
    {
        var t = Local("t", task);
        var m = Local("m", f.Engine, infers: true);
        var lease = alias == "a readonly ref local" ? new LocalVariable("r", f.Engine) { IsRef = true, IsReadonly = true } : Local("l", f.Engine, OwnershipKind.Frozen);
        var boolean = f.Model.Type("Boolean");
        Statement lent = alias switch
        {
            "an is-pattern variable" => new IfStatement(
                new IsPatternExpression(HandBuiltModel.Node(), Ref(e), new TypeTestPattern(HandBuiltModel.Node(), f.Engine, m), boolean), HandBuiltModel.Block(Run(Assign(Ref(t), Pass(peek, Ref(m))))), null),
            "a switch-expression arm variable" => Run(Assign(Ref(t), new SwitchExpression(
                HandBuiltModel.Node(), Ref(e), [new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), f.Engine, m), null, Pass(peek, Ref(m)))], task))),
            _ => HandBuiltModel.Block(Declare(lease, Ref(e)), Run(Assign(Ref(t), Pass(peek, Ref(lease))))),
        };
        Statement[] body = awaited
            ? [Declare(e, New(f.Engine)), Declare(t, Pass(idle)), lent, Run(Await(Ref(t))), Run(CallOn(Ref(e, 37), f.Rev, 37))]
            : [Declare(e, New(f.Engine)), Declare(t, Pass(idle)), lent, Run(CallOn(Ref(e, 37), f.Rev, 37)), Run(Await(Ref(t)))];

        var found = Flow(body);
        if(awaited)
        {
            Assert.Empty(found);
        }
        else
        {
            AssertLeaseAt37(found);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AwaitingTheNarrowedVariableOfAHeldTaskEndsItsLoans(bool awaited)
    {
        var held = Local("held", task);
        var k = Local("k", task);
        var test = new IsPatternExpression(HandBuiltModel.Node(), Ref(held), new TypeTestPattern(HandBuiltModel.Node(), task, k), f.Model.Type("Boolean"));
        Statement[] inside = awaited ? [Run(Await(Ref(k))), Run(CallOn(Ref(e, 37), f.Rev, 37))] : [Run(CallOn(Ref(e, 37), f.Rev, 37)), Run(Await(Ref(k)))];

        var found = Flow(Declare(e, New(f.Engine)), Declare(held, Pass(work, Ref(e))), new IfStatement(test, HandBuiltModel.Block(inside), null));
        if(awaited)
        {
            Assert.Empty(found);
        }
        else
        {
            AssertLeaseAt37(found);
        }
    }

    [Theory]
    [InlineData("a named binding", false)]
    [InlineData("a named binding", true)]
    [InlineData("an unnamed construction", false)]
    [InlineData("an unnamed construction", true)]
    public void ACallWhoseContextClauseReadsAnInstalledValueLendsItToItsTask(string installed, bool escapes)
    {
        var ticket = f.Ticket;
        var reads = Async("Reads", task);
        reads.ContextBindingsList.Add(new ContextBinding(ticket, "t"));
        var tk = Local("tk", ticket);
        var stash = Local("stash", task);
        Statement[] inside = escapes ? [Run(Await(Pass(keep, Pass(reads, 37))))]
            : installed == "a named binding" ? [Declare(stash, Pass(reads)), Run(Assign(Access(Ref(tk, 37), f.Id), HandBuiltModel.Literal(f.Int32, 9L))), Run(Await(Ref(stash)))]
            : [Declare(stash, Pass(reads)), Run(Await(Ref(stash)))];
        var scope = installed == "a named binding" ? new WithBlockStatement(New(ticket), HandBuiltModel.Block(inside), tk) : new WithBlockStatement(New(ticket), HandBuiltModel.Block(inside));

        var found = Flow(scope);
        if(escapes)
        {
            AssertEscapeAt37(found, "pass");
        }
        else if(installed == "a named binding")
        {
            AssertLeaseAt37(found);
        }
        else
        {
            Assert.Empty(found);
        }
    }

    [Fact]
    public void ACallWhoseContextClauseReadsNoInstalledValueLendsNothing()
    {
        var reads = Async("Reads", task);
        reads.ContextBindingsList.Add(new ContextBinding(f.Ticket, "t"));

        Assert.Empty(Flow(Run(Await(Pass(keep, Pass(reads, 37))))));
    }

    private IMistType ValueTask()
    {
        var valueTask = f.Model.Type("ValueTask<>");
        valueTask.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear, IsIntrinsic = true };
        valueTask.MethodsList.Add(new Method("Drop", f.Int32, [], new MemberModifiers { IsIntrinsic = true }) { DeclaringType = valueTask });
        return f.Model.Interner.GetOrCreateConstructedType(valueTask, [f.Int32]);
    }

    private static void AssertLeaseAt37(IReadOnlyList<Diagnostic> found)
    {
        var lease = Assert.Single(found);
        Assert.Equal("MIST0229", lease.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(lease.Location).Offset);
    }

    private static void AssertEscapeAt37(IReadOnlyList<Diagnostic> found, string action)
    {
        var escape = Assert.Single(found);
        Assert.Equal("MIST0601", escape.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(escape.Location).Offset);
        Assert.StartsWith($"Cannot {action} ", escape.Message, StringComparison.Ordinal);
    }

    private IReadOnlyList<Diagnostic> Flow(params Statement[] statements)
    {
        return f.Model.Analyze(new OwnershipAnalyzer(), HandBuiltModel.Block(statements));
    }

    private IReadOnlyList<Diagnostic> FlowOnThis(params Statement[] statements)
    {
        var member = f.Body(f.Engine, "Run", ThisTier.Borrowed, statements);
        return f.Model.Analyze(new OwnershipAnalyzer(), member.Body!, member: member);
    }

    private IMistType Function(IMistType result)
    {
        return f.Model.Interner.GetOrCreateFunctionType([], result, false);
    }

    private static InvocationExpression Bare(Method method, int offset = 0)
    {
        return new InvocationExpression(HandBuiltModel.Node(offset), new MethodReferenceExpression(HandBuiltModel.Node(offset), method), [], method.ReturnType, method, []) { InAsyncContext = true };
    }

    private InvocationExpression Await(Expression awaited)
    {
        return new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), awaited, "Drop", f.Int32), [], f.Int32, drop, []);
    }

    private static Method Async(string name, IMistType returns, params Parameter[] parameters)
    {
        return new Method(name, returns, [.. parameters], new MemberModifiers { IsStatic = true, IsAsync = true, Accessibility = Accessibility.Public });
    }

    private static Parameter Tiered(string name, IMistType type, OwnershipKind ownership)
    {
        return new Parameter(name, type, new ParameterModifier(false, false, ownership)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(41) };
    }

    private static InvocationExpression Pass(Method method, params Expression[] arguments)
    {
        return Pass(method, inAsync: true, arguments);
    }

    private static InvocationExpression Pass(Method method, int offset, params Expression[] arguments)
    {
        return Invoke(method, inAsync: true, offset, arguments);
    }

    private static InvocationExpression Pass(Method method, bool inAsync, params Expression[] arguments)
    {
        return Invoke(method, inAsync, 0, arguments);
    }

    private static InvocationExpression Invoke(Method method, bool inAsync, int offset, Expression[] arguments)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(offset), new MethodReferenceExpression(HandBuiltModel.Node(offset), method), arguments, method.ReturnType, method,
            [.. method.ParametersList.Select(parameter => parameter.Type)])
        {
            InAsyncContext = inAsync,
        };
    }
}