using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

/// <summary>
/// A scope awaits the task its holder has at the end, however the holder came by it (structured-concurrency 7.4).
/// </summary>
[Trait("Tier", "2")]
public sealed class TaskHolderEmissionTests
{
    private readonly LifetimeFragments f = new();
    private readonly LocalVariable held;

    public TaskHolderEmissionTests()
    {
        held = f.Local("t", f.Task);
    }

    [Fact]
    public void ALocalDeclaredWithoutAnInitializerIsAwaitedAtItsScopesEnd()
    {
        var emitted = EmitSuspending(Declare(held, null), Run(Assign(held, Started("First"))), Run(f.Call(f.Risky)));

        AssertInOrder(emitted, "t = default!;", "try", "t = First();", "Risky();", "finally", "if (t is { } __e1) { await __e1; }");
        Assert.DoesNotContain("List<", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void EachTaskOfADeconstructionIsAwaitedAtItsScopesEnd()
    {
        var other = f.Local("u", f.Task);
        var emitted = EmitSuspending(new TupleDeconstructionStatement([held, other], f.Tuple(Started("First"), Started("Second"))), Run(f.Call(f.Risky)));

        AssertInOrder(emitted, "(First(), Second());", "Risky();", "await u;", "await t;");
    }

    [Theory]
    [InlineData("captured", "if (t is { IsCompleted: false } __e1) { await __e1; }")]
    [InlineData("aliased", "if (t is { IsCompleted: false } __e1) { await __e1; }")]
    [InlineData("stored from another holder", "if (t is { IsCompleted: false } __e1) { await __e1; }")]
    [InlineData("awaited", "if (t is { } __e1) { await __e1; }")]
    public void ATaskSomethingMayHaveReadIsAwaitedOnlyWhileItRuns(string use, string expected)
    {
        var other = f.Local("u", f.Task);
        Statement[] rest = use switch
        {
            "captured" => [Run(Assign(held, Started("First"))), Run(f.Lambda(HandBuiltModel.Block(Run(Ref(held)))))],
            "aliased" => [Run(Assign(held, Started("First"))), Declare(other, Ref(held))],
            "awaited" => [Run(Assign(held, Started("First"))), Run(DropOf(Ref(held)))],
            _ => [Declare(other, Started("First")), Run(Assign(held, Ref(other)))],
        };

        Assert.Contains(expected, EmitSuspending([Declare(held, null), .. rest]), StringComparison.Ordinal);
    }

    [Fact]
    public void APathThatHandsTheTaskOnLeavesItToTheCall()
    {
        var emitted = EmitSuspending(Declare(held, null), Run(Assign(held, Started("First"))),
            f.If(HandBuiltModel.Block(Run(f.Call(f.Risky)), Run(Assign(held, Started("Recover", Ref(held)))), Run(Started("Recover", Ref(held))))));

        AssertInOrder(emitted, "t = default!;", "var __e1 = true;", "ref __e1", "if (__e1)", "await ");
    }

    [Theory]
    [InlineData("returned")]
    [InlineData("handed on")]
    [InlineData("never stored")]
    public void ALocalThatHoldsNoTaskAtTheEndAwaitsNothing(string use)
    {
        Statement[] rest = use switch
        {
            "returned" => [Run(Assign(held, Started("First"))), Return(Ref(held))],
            "handed on" => [Run(Assign(held, Started("First"))), Run(f.Call(f.Storing(), Ref(held)))],
            _ => [Run(f.Call(f.Risky))],
        };

        var emitted = EmitSuspending([Declare(held, null), .. rest]);

        Assert.DoesNotContain("await", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("default!", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void ALocalIsAwaitedForItsLastTaskAfterAnEarlierOneIsHandedOn()
    {
        var emitted = EmitSuspending(Declare(held, Started("First")), Run(Assign(held, Started("Recover", Ref(held)))), Run(Assign(held, Started("Second"))));

        AssertInOrder(emitted, "t = First();", "var __e2 = true;", "Recover(MistOwnership.Handed", "MistTasks.Replacing", "if (__e2)", "await t;", "WhenAll(__e1);");
    }

    [Theory]
    [InlineData("replaced", LifetimeRelease.Guarded)]
    [InlineData("replaced in a loop header", LifetimeRelease.Guarded)]
    [InlineData("replaced, then handed on", LifetimeRelease.None)]
    [InlineData("replaced, then handed on in a branch", LifetimeRelease.Guarded)]
    [InlineData("replaced, then returned", LifetimeRelease.None)]
    [InlineData("kept", LifetimeRelease.None)]
    public void ATaskHandedOnLeavesOnlyTheTaskStoredAfterItOwed(string after, object expected)
    {
        var declaration = Declare(held, Started("First"));
        var handing = Run(f.Call(f.Storing(), Ref(held)));
        var replacing = Run(Assign(held, Started("Second")));
        var body = after switch
        {
            "replaced" => HandBuiltModel.Block(declaration, handing, replacing),
            "replaced in a loop header" => HandBuiltModel.Block(f.For(declaration, HandBuiltModel.Block(handing, replacing))),
            "replaced, then handed on" => HandBuiltModel.Block(declaration, replacing, handing),
            "replaced, then handed on in a branch" => HandBuiltModel.Block(declaration, replacing, f.If(HandBuiltModel.Block(handing))),
            "replaced, then returned" => HandBuiltModel.Block(declaration, handing, replacing, Return(Ref(held))),
            _ => HandBuiltModel.Block(declaration, handing),
        };

        Assert.Equal(expected, LocalLifetimes.Plan(new FlowGraphs(), body).ReleaseOf(held));
    }

    [Theory]
    [InlineData(false, HeldTask.Watched)]
    [InlineData(true, HeldTask.Unread)]
    public void OnlyATaskACallMayStillWatchLeavesItsFaultToThatCall(bool replaced, object expected)
    {
        var watching = new Method("Watch", f.Task, [new Parameter("p", f.Task)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var body = HandBuiltModel.Block([Declare(held, Started("First")), Run(f.Call(watching, Ref(held))), .. replaced ? [Run(Assign(held, Started("Second")))] : Array.Empty<Statement>()]);

        Assert.Equal(expected, LocalLifetimes.Plan(new FlowGraphs(), body).TaskOf(held));
    }

    [Fact]
    public void AnInitializedLocalWhoseTaskIsNeverHandedOnKeepsItsUnconditionalAwait()
    {
        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Declare(held, Started("First")), Run(Assign(held, Started("Second")))));

        Assert.Null(plan.TaskOf(held));
        Assert.False(plan.Covers(held));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AResultNobodyReadIsDroppedWithItsTask(bool deconstructed)
    {
        var local = f.Local("t", f.TaskOf(f.Shared));
        var emitted = deconstructed
            ? EmitSuspending(new TupleDeconstructionStatement([local, f.Local("n", f.Int32)], f.Tuple(Started("Open", local.Type), HandBuiltModel.Literal(f.Int32, 2))))
            : EmitSuspending(Declare(local, null), Run(Assign(local, Started("Open", local.Type))));

        AssertInOrder(emitted, "Open()", "(await ", ".Drop();");
    }

    [Fact]
    public void TheFirstTaskStoredReplacesNone()
    {
        var emitted = EmitSuspending(Declare(held, null), Run(Assign(held, Started("First"))), Run(Assign(held, Started("Second"))));

        AssertInOrder(emitted, "t = First();", "MistTasks.Replacing<System.Threading.Tasks.Task<int>>(Second(), t, ");
    }

    [Fact]
    public void ADeconstructedTaskThatIsReplacedIsAwaitedWithTheOneThatReplacedIt()
    {
        var emitted = EmitSuspending(new TupleDeconstructionStatement([held, f.Local("n", f.Int32)], f.Tuple(Started("First"), HandBuiltModel.Literal(f.Int32, 2))),
            Run(Assign(held, Started("Second"))));

        AssertInOrder(emitted, "MistTasks.Replacing<System.Threading.Tasks.Task<int>>(Second(), t, __e1", "await t;", "WhenAll(__e1);");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AValueTaskIsFollowedOnlyWhereNothingElseMayTakeIt(bool aliased)
    {
        var local = f.Local("v", f.ValueTask);
        var body = HandBuiltModel.Block(Declare(local, null), Run(Assign(local, Started("First", f.ValueTask))),
            aliased ? Declare(f.Local("w", f.ValueTask), Ref(local)) : Run(f.Call(f.Risky)));

        Assert.Equal(aliased ? LifetimeRelease.None : LifetimeRelease.Guarded, LocalLifetimes.Plan(new FlowGraphs(), body).ReleaseOf(local));
    }

    private static void AssertInOrder(string emitted, params string[] parts)
    {
        var from = 0;
        foreach(var part in parts)
        {
            var at = emitted.IndexOf(part, from, StringComparison.Ordinal);
            Assert.True(at >= 0, $"'{part}' is missing or out of order in:\n{emitted}");
            from = at + part.Length;
        }
    }

    private static string EmitSuspending(params Statement[] statements)
    {
        var emitted = "";
        var body = HandBuiltModel.Block(statements);
        using var active = LifetimeLowering.Enter(LocalLifetimes.Plan(new FlowGraphs(), body));
        BodyEmitter.WithCleanupAwaits(asynchronous: true, body: null, () => emitted = Emitted(body));
        return emitted;
    }

    private InvocationExpression Started(string name, params Expression[] arguments)
    {
        return Started(name, f.Task, arguments);
    }

    private InvocationExpression Started(string name, IMistType type, params Expression[] arguments)
    {
        var parameters = arguments.Select((argument, index) => new Parameter($"p{index}", argument.Type)).ToArray();
        var method = new Method(name, type, [.. parameters], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = f.Sink,
            Body = parameters.Length > 0 ? HandBuiltModel.Block(Return(Ref(parameters[0]))) : null,
        };
        return new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), arguments, type, method,
            [.. arguments.Select(argument => argument.Type)])
        {
            InAsyncContext = true,
        };
    }
}