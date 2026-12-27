using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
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
public sealed class ReplacedTaskEmissionTests
{
    private readonly LifetimeFragments f = new();
    private readonly LocalVariable held;

    public ReplacedTaskEmissionTests()
    {
        held = f.Local("t", f.Task);
    }

    [Fact]
    public void AReplacedTaskIsAwaitedWithTheOneThatReplacedIt()
    {
        var emitted = EmitSuspending(Declare(held, Started("First")), Run(Assign(held, Started("Second"))));

        AssertInOrder(emitted, "var __e1 = new System.Collections.Generic.List<System.Threading.Tasks.Task>();", "t = First();",
            "t = MistTasks.Replacing<System.Threading.Tasks.Task<int>>(Second(), t, __e1, static ", ", false);",
            "await t;", "await System.Threading.Tasks.Task.WhenAll(__e1);");
    }

    [Fact]
    public void ATaskLocalNothingReplacesKeepsNoList()
    {
        var emitted = EmitSuspending(Declare(held, Started("First")), Run(f.Call(f.Risky)));

        Assert.Contains("await t;", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("List<", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void AReplacedTaskTheMethodReturnsIsLeftToItsCaller()
    {
        var emitted = EmitSuspending(Declare(held, Started("First")), Run(Assign(held, Started("Second"))), Return(Ref(held)));

        AssertInOrder(emitted, "MistTasks.Replacing", "__e1.RemoveAll(", "return t;");
    }

    [Fact]
    public void AReplacedTaskReturnedThroughARefLocalIsReadBeforeTheListIsSearched()
    {
        var alias = new LocalVariable("r", f.Task) { IsRef = true };
        var emitted = EmitSuspending(Declare(held, Started("First")), Run(Assign(held, Started("Second"))), Declare(alias, Ref(held)), Return(Ref(alias)));

        AssertInOrder(emitted, "var __e3 = r;", "__e1.RemoveAll(__e4 => (object)__e4 == __e3);", "return r;");
    }

    [Fact]
    public void ATaskHandedToTheCallThatReplacesItIsLeftToThatCall()
    {
        var emitted = EmitSuspending(Declare(held, Started("First")), Run(Assign(held, Started("Recover", Ref(held)))));

        AssertInOrder(emitted, "t = Recover(MistOwnership.Handed", "await t;");
        Assert.DoesNotContain("List<", emitted, StringComparison.Ordinal);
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

    [Fact]
    public void AReplacedTaskACallStillWatchesIsAwaitedWithoutItsFault()
    {
        var emitted = EmitSuspending(Declare(held, Started("First")), Run(Assign(held, Watching(Ref(held)))));

        AssertInOrder(emitted, "MistTasks.Replacing", "(Watch(t), t, __e1, static ", "System.Threading.Tasks.Task.WhenAny(", "await t;", "WhenAll(__e1);");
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