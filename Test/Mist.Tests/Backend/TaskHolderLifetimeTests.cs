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
public sealed class TaskHolderLifetimeTests
{
    private readonly LifetimeFragments f = new();
    private readonly LocalVariable held;

    public TaskHolderLifetimeTests()
    {
        held = f.Local("t", f.Task);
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
    public void AValueTaskIsFollowedOnlyWhereNothingElseMayTakeIt(bool aliased)
    {
        var local = f.Local("v", f.ValueTask);
        var body = HandBuiltModel.Block(Declare(local, null), Run(Assign(local, Started("First", f.ValueTask))),
            aliased ? Declare(f.Local("w", f.ValueTask), Ref(local)) : Run(f.Call(f.Risky)));

        Assert.Equal(aliased ? LifetimeRelease.None : LifetimeRelease.Guarded, LocalLifetimes.Plan(new FlowGraphs(), body).ReleaseOf(local));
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