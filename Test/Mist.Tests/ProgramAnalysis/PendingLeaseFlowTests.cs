using Mist.Common.Diagnostics;
using Mist.Generated;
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