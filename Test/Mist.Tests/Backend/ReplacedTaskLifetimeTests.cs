using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

/// <summary>
/// A task local's scope awaits every task the local held, the replaced ones included (structured-concurrency 7.2).
/// </summary>
[Trait("Tier", "2")]
public sealed class ReplacedTaskLifetimeTests
{
    private readonly LifetimeFragments f = new();
    private readonly LocalVariable held;

    public ReplacedTaskLifetimeTests()
    {
        held = f.Local("t", f.Task);
    }

    [Theory]
    [InlineData("nothing", HeldTask.Unread)]
    [InlineData("read", HeldTask.Read)]
    [InlineData("read in a branch", HeldTask.Read)]
    [InlineData("captured", HeldTask.Read)]
    [InlineData("handed on in a lambda", HeldTask.Read)]
    [InlineData("handed on", null)]
    [InlineData("handed on in a branch", null)]
    [InlineData("handed on, then replaced", HeldTask.Unread)]
    [InlineData("passed to a call still running", HeldTask.Watched)]
    [InlineData("passed to a call awaited in place", HeldTask.Read)]
    public void AReplacedTaskIsOwedByWhatMayHaveBecomeOfIt(string between, object? expected)
    {
        var declaration = Declare(held, Started("First"));
        var replacement = Assign(held, Started("Second"));
        var handing = Run(Started("Recover", Ref(held)));
        Statement middle = between switch
        {
            "read" => Run(Ref(held)),
            "read in a branch" => f.If(HandBuiltModel.Block(Run(Ref(held)))),
            "captured" => Run(f.Lambda(HandBuiltModel.Block(Run(Ref(held))))),
            "handed on in a lambda" => Run(f.Lambda(HandBuiltModel.Block(handing))),
            "handed on" => handing,
            "passed to a call still running" => Run(Watching(Ref(held))),
            "passed to a call awaited in place" => Run(DropOf(Watching(Ref(held)))),
            "handed on in a branch" => f.If(HandBuiltModel.Block(handing)),
            "handed on, then replaced" => HandBuiltModel.Block(handing, Run(Assign(held, Started("Third")))),
            _ => Run(f.Call(f.Risky)),
        };

        var owed = ReplacedTasks.Owed(new FlowGraphs(), declaration, [middle, Run(replacement)], LifetimeRelease.AtExit);

        Assert.Equal(expected, owed.TryGetValue(replacement, out var state) ? state : null);
    }

    [Theory]
    [InlineData("nothing", true)]
    [InlineData("handed on", false)]
    [InlineData("returned", true)]
    public void AReplacementInALambdaFollowsWhatTheWholeScopeDoesWithTheTask(string after, bool owes)
    {
        var replacement = Assign(held, Started("Second"));
        Statement last = after switch
        {
            "handed on" => Run(Started("Recover", Ref(held))),
            "returned" => Return(Ref(held)),
            _ => Run(f.Call(f.Risky)),
        };

        var owed = ReplacedTasks.Owed(new FlowGraphs(), Declare(held, Started("First")), [Run(f.Lambda(HandBuiltModel.Block(Run(replacement)))), last], LifetimeRelease.AtExit);

        Assert.Equal(owes, owed.ContainsKey(replacement));
    }

    private InvocationExpression Watching(Expression passed)
    {
        var method = new Method("Watch", f.Task, [new Parameter("p", passed.Type)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        return new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), [passed], f.Task, method, [passed.Type])
        {
            InAsyncContext = true,
        };
    }

    private InvocationExpression Started(string name, params Expression[] arguments)
    {
        var parameters = arguments.Select((argument, index) => new Parameter($"p{index}", argument.Type)).ToArray();
        var method = new Method(name, f.Task, [.. parameters], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = f.Sink,
            Body = parameters.Length > 0 ? HandBuiltModel.Block(Return(Ref(parameters[0]))) : null,
        };
        return new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), arguments, f.Task, method,
            [.. arguments.Select(argument => argument.Type)])
        {
            InAsyncContext = true,
        };
    }
}