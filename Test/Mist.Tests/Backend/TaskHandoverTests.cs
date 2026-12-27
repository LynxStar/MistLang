using System.Collections;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

/// <summary>
/// A callee that stores or returns a passed task on only some paths leaves its caller owing the task on the others
/// (structured-concurrency 7.2, 7.3 and 7.7).
/// </summary>
public sealed class TaskHandoverTests
{
    private readonly LifetimeFragments f = new();
    private readonly ResultModel results = new();
    private readonly LocalVariable held;
    private readonly Parameter pending;

    public TaskHandoverTests()
    {
        held = f.Local("t", f.Task);
        pending = new Parameter("p", f.Task);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("ignored", "Unread", false)]
    [InlineData("stored", "HandedOn", true)]
    [InlineData("stored on one path", "Unread", true)]
    [InlineData("returned on one path", "Unread", true)]
    [InlineData("stored on both paths", "HandedOn", true)]
    [InlineData("stored on one path and returned on the other", "HandedOn", true)]
    [InlineData("awaited, then stored on one path", "Read", true)]
    [InlineData("passed on one path to a callee that stores it", "Unread", true)]
    [InlineData("passed to a callee that stores it on one path", "Unread", true)]
    [InlineData("replaced on one path, then stored", "Read", true)]
    [InlineData("stored, then replaced", "HandedOn", true)]
    [InlineData("stored in a lambda", "Unread", true)]
    [InlineData("stored after an early return", "Unread", true)]
    [InlineData("passed beside a failure that returns early", "Unread", true)]
    public void OnlyATaskHandedOnAlongEveryPathLeavesItsCaller(string use, string expected, bool mayHandOn)
    {
        var call = f.Call(Callee(use), Ref(held));

        Assert.Equal(expected, PassedTasks.Of(new FlowGraphs(), call, 0).ToString());
        Assert.Equal(mayHandOn, PassedTasks.MayHandOn(new FlowGraphs(), call, 0));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("stored", "")]
    [InlineData("stored on both paths", "")]
    [InlineData("stored on one path", "Stored")]
    [InlineData("returned on one path", "Returned")]
    [InlineData("passed on one path to a callee that stores it", "Stored")]
    [InlineData("passed on one path to a callee that returns it", "Returned")]
    [InlineData("passed to a callee that stores it on one path", "")]
    [InlineData("passed beside a failure that returns early", "")]
    public void ACalleeRecordsEachHandoverItsCallerCannotAssume(string use, string expected)
    {
        Assert.Equal(expected, string.Join(", ", TaskHandovers.RecordedIn(new FlowGraphs(), Callee(use)).Select(place => place.Value)));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true)]
    [InlineData(false)]
    public void AGenericCalleeRecordsOnlyForATypeSomeCallFillsWithATask(bool passesTask)
    {
        var method = new Method("Choose", f.Void, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var element = new Parameter("value", new TypeParameter("T", 0, f.Sink.Scope, f.Sink));
        method.ParametersList.Add(element);
        var body = HandBuiltModel.Block(Run(f.Call(method, passesTask ? Ref(held) : HandBuiltModel.Literal(f.Int32, 1))));

        Assert.Equal(passesTask, new TaskElements([new SourceRoot(body, null, null!, null)]).MayBeTask(element));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, null)]
    [InlineData(false, null)]
    public void IndependentCallsOfTheSameCalleeHandOnTheTaskOnEitherBranch(bool returns, bool? condition)
    {
        var target = returns ? Returning(new Parameter("q", f.Task)) : f.Storing();
        Statement handover()
        {
            var call = f.Call(target, Ref(pending));
            return returns ? Return(call) : Run(call);
        }

        Expression branch = condition.HasValue ? HandBuiltModel.Literal(f.Boolean, condition.Value) : f.Condition();
        var body = returns
            ? HandBuiltModel.Block(new IfStatement(branch, HandBuiltModel.Block(handover()), null), handover())
            : HandBuiltModel.Block(new IfStatement(branch, HandBuiltModel.Block(handover()), HandBuiltModel.Block(handover())));
        var callee = new Method("Both", returns ? f.Task : f.Void, [pending], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink, Body = body };
        var call = f.Call(callee, Ref(held));

        Assert.Equal(HeldTask.HandedOn, PassedTasks.Of(new FlowGraphs(), call, 0));
        Assert.True(PassedTasks.MayHandOn(new FlowGraphs(), call, 0));
        Assert.False(PassedTasks.Keeps(new FlowGraphs(), call, 0));
        Assert.Empty(TaskHandovers.RecordedIn(new FlowGraphs(), callee));
        Assert.DoesNotContain("await", EmitSuspending(returns ? Return(f.Call(callee, Started())) : Run(f.Call(callee, Started()))), StringComparison.Ordinal);
        Assert.DoesNotContain("await", EmitSuspending(Declare(held, Started()), returns ? Return(call) : Run(call)), StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void RecursiveCallsDoNotHideAnIndependentHandover(bool mutual)
    {
        List<Statement> statements = [];
        var callee = new Method("Again", f.Task, [pending], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink, Body = new Block(new BlockNode()) { Statements = statements } };
        var other = new Parameter("q", f.Task);
        var recursive = mutual
            ? new Method("Through", f.Task, [other], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink, Body = HandBuiltModel.Block(Return(f.Call(callee, Ref(other)))) }
            : callee;
        var returning = Returning(new Parameter("r", f.Task));
        statements.AddRange([Run(f.Call(recursive, Ref(pending))), Return(f.Call(returning, Ref(pending)))]);

        Assert.Equal(HeldTask.HandedOn, PassedTasks.Of(new FlowGraphs(), f.Call(callee, Ref(held)), 0));
        Assert.Empty(TaskHandovers.RecordedIn(new FlowGraphs(), callee));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(18, false)]
    [InlineData(8, true)]
    public void ACalleeIsNotJudgedAgainForEachCallPath(int count, bool mutual)
    {
        var parameters = Enumerable.Range(0, count).Select(i => new Parameter($"p{i}", f.Task)).ToList();
        var bodies = parameters.Select(_ => new CountedStatements()).ToList();
        var callees = parameters.Select((parameter, i) => new Method($"F{i}", f.Task, [parameter], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = f.Sink,
            Body = new Block(new BlockNode()) { Statements = bodies[i] },
        }).ToList();
        for(var i = 0; i < count; i++)
        {
            var from = i;
            var targets = mutual ? Enumerable.Range(0, count).Where(to => to != from) : from + 1 < count ? [from + 1, from + 1] : [];
            bodies[i].Items.AddRange(targets.Select(to => f.If(HandBuiltModel.Block(Return(f.Call(callees[to], Ref(parameters[from])))))));
            bodies[i].Items.Add(Return(Ref(parameters[i])));
        }

        var call = f.Call(callees[0], Ref(held));

        Assert.Equal(mutual ? HeldTask.Unread : HeldTask.HandedOn, PassedTasks.Of(new FlowGraphs(), call, 0));
        Assert.True(PassedTasks.MayHandOn(new FlowGraphs(), call, 0));
        Assert.All(bodies, body => Assert.InRange(body.Reads, 1, 20));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("stored on one path", "= MistTasks.Stored(p);")]
    [InlineData("returned on one path", "return MistTasks.Returned(p);")]
    public void ARecordIsMadeWhereTheTaskIsHandedOn(string use, string record)
    {
        Assert.Contains(record, EmittedMethod(Callee(use)), StringComparison.Ordinal);
        Assert.DoesNotContain("MistTasks", EmittedMethod(Callee("stored")), StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("stored on one path", "is { } __e", "MistTasks.Kept(")]
    [InlineData("awaited, then stored on one path", "is { IsCompleted: false } __e", "MistTasks.Kept(")]
    public void ACallerAwaitsATaskNothingRecorded(string use, string test, string kept)
    {
        var started = EmitSuspending(Run(f.Call(Callee(use), Started())), Run(f.Call(f.Risky)));
        var local = EmitSuspending(Declare(held, Started()), Run(f.Call(Callee(use), Ref(held))));

        AssertInOrder(started, "try", "= MistTasks.Passed(First())", "Risky();", "finally", kept, test, "await");
        AssertInOrder(local, "t = First();", "try", "MistTasks.Passed(t)", "finally", kept + "t)", test, "await");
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

    private static ExpressionStatement StoreIn(Field slot, Parameter parameter)
    {
        return Run(Store(slot, Ref(parameter)));
    }

    private Method Callee(string use)
    {
        List<Statement> body = [];
        var method = f.Function("Take", new Block(new BlockNode()) { Statements = body }, pending);
        var slot = new Field("Pending", f.Task, OwnershipKind.Unrestricted, default) { DeclaringType = f.Holder };
        var other = new Parameter("q", f.Task);
        var stored = HandBuiltModel.Block(StoreIn(slot, pending));
        body.AddRange(use switch
        {
            "stored" => [StoreIn(slot, pending)],
            "stored on one path" => [f.If(stored)],
            "returned on one path" => [f.If(HandBuiltModel.Block(Return(Ref(pending))))],
            "stored on both paths" => [f.If(stored, HandBuiltModel.Block(StoreIn(slot, pending)))],
            "stored on one path and returned on the other" => [f.If(stored, HandBuiltModel.Block(Return(Ref(pending))))],
            "awaited, then stored on one path" => [Run(DropOf(Ref(pending))), f.If(stored)],
            "passed on one path to a callee that stores it" => [f.If(HandBuiltModel.Block(Run(f.Call(f.Storing(), Ref(pending)))))],
            "passed on one path to a callee that returns it" => [f.If(HandBuiltModel.Block(Run(f.Call(Returning(other), Ref(pending)))))],
            "passed to a callee that stores it on one path" => [Run(f.Call(f.Function("Maybe", HandBuiltModel.Block(f.If(HandBuiltModel.Block(StoreIn(slot, other)))), other), Ref(pending)))],
            "replaced on one path, then stored" => [f.If(HandBuiltModel.Block(Run(Assign(Ref(pending).Local, Started())))), StoreIn(slot, pending)],
            "stored, then replaced" => [StoreIn(slot, pending), Run(Assign(Ref(pending).Local, Started()))],
            "stored in a lambda" => [Run(f.Lambda(stored))],
            "stored after an early return" => [f.If(HandBuiltModel.Block(Return(HandBuiltModel.Literal(f.Int32, 1)))), StoreIn(slot, pending)],
            "passed beside a failure that returns early" => [Run(f.Call(Pairing(slot), Ref(pending), Failing()))],
            _ => Array.Empty<Statement>(),
        });
        return method;
    }

    private Method Returning(Parameter parameter)
    {
        return new Method("Same", f.Task, [parameter], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink, Body = HandBuiltModel.Block(Return(Ref(parameter))) };
    }

    private Method Pairing(Field slot)
    {
        var first = new Parameter("s", f.Task);
        return f.Function("Pair", HandBuiltModel.Block(StoreIn(slot, first)), first, new Parameter("n", f.Int32));
    }

    private ResultPropagationExpression Failing()
    {
        var result = new LocalVariable("r", results.Result(results.Integer, results.Text));
        return results.Propagate(Ref(result), null);
    }

    private InvocationExpression Started()
    {
        var method = new Method("First", f.Task, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        return new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), [], method.ReturnType, method, [])
        {
            InAsyncContext = true,
        };
    }

    private sealed class CountedStatements : IReadOnlyList<Statement>
    {
        public List<Statement> Items { get; } = [];

        public int Reads { get; private set; }

        public int Count => Items.Count;

        public Statement this[int index] => Items[index];

        public IEnumerator<Statement> GetEnumerator()
        {
            Reads++;
            return Items.GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }
    }
}