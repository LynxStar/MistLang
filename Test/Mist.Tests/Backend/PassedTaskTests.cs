using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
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
/// A task passed by value stays its caller's to await (structured-concurrency 7.7), and a linear one is its callee's to
/// complete once (drop-semantics 9.6).
/// </summary>
public sealed class PassedTaskTests
{
    private readonly LifetimeFragments f = new();
    private readonly LocalVariable held;
    private readonly Parameter pending;

    public PassedTaskTests()
    {
        held = f.Local("t", f.Task);
        pending = new Parameter("p", f.Task);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("ignored", "Unread")]
    [InlineData("passed to a callee that ignores it", "Unread")]
    [InlineData("passed to itself", "Unread")]
    [InlineData("awaited", "Read")]
    [InlineData("awaited in a lambda", "Read")]
    [InlineData("passed to a callee without a body", "Read")]
    [InlineData("returned", "HandedOn")]
    [InlineData("returned in a tuple", "HandedOn")]
    [InlineData("stored", "HandedOn")]
    [InlineData("stored through a reference", "HandedOn")]
    [InlineData("stored in a local", "Read")]
    [InlineData("passed to a callee that stores it", "HandedOn")]
    public void TheCallerOwesATaskItsCalleeDoesNotHandOn(string use, string expected)
    {
        List<Statement> body = [];
        var method = f.Function("Take", new Block(new BlockNode()) { Statements = body }, pending);
        body.AddRange(use switch
        {
            "passed to a callee that ignores it" => [Run(f.Call(Taking(new Parameter("q", f.Task)), Ref(pending)))],
            "passed to a callee without a body" => [Run(f.Call(Bodyless(new Parameter("q", f.Task)), Ref(pending)))],
            "passed to a callee that stores it" => [Run(f.Call(f.Storing(), Ref(pending)))],
            "awaited" => [Run(DropOf(Ref(pending)))],
            "awaited in a lambda" => [Run(f.Lambda(HandBuiltModel.Block(Run(DropOf(Ref(pending))))))],
            "returned" => [Return(Ref(pending))],
            "returned in a tuple" => [Return(f.Tuple(Ref(pending), HandBuiltModel.Literal(f.Int32, 1)))],
            "stored" => [Run(Store(Slot(), Ref(pending)))],
            "stored through a reference" => [Run(Assign(new LocalVariable("r", f.Task) { IsRef = true }, Ref(pending)))],
            "stored in a local" => [Run(Assign(f.Local("u", f.Task), Ref(pending)))],
            "passed to itself" => [Run(f.Call(method, Ref(pending)))],
            _ => Array.Empty<Statement>(),
        });

        Assert.Equal(expected, PassedTasks.Of(new FlowGraphs(), f.Call(method, Ref(held)), 0).ToString());
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("a slot others may fill", "Read")]
    [InlineData("an element of a container", "HandedOn")]
    [InlineData("a reference", "Nothing")]
    [InlineData("a moved linear task", "Nothing")]
    [InlineData("a lent linear task", "Unread")]
    [InlineData("no task", "Nothing")]
    public void ACalleesDeclarationDecidesWhereItsBodyCannot(string passed, string expected)
    {
        var container = HandBuiltModel.Class("Bag");
        var element = new TypeParameter("T", 0, container.Scope, container);
        container.TypeParametersList.Add(element);
        var linear = Ref(f.Local("v", f.ValueTask));
        var call = passed switch
        {
            "a slot others may fill" => f.Call(new Method("Put", f.Void, [pending], default) { DeclaringType = new AbstractType("ISink", "Probe", null, null, null), Body = HandBuiltModel.Block() }, Ref(held)),
            "an element of a container" => f.Call(new Method("Add", f.Void, [new Parameter("item", element)], default) { DeclaringType = container }, Ref(held)),
            "a reference" => f.Call(Taking(new Parameter("p", f.Task, new ParameterModifier { IsRef = true, Direction = ByRefDirection.Ref })), Ref(held)),
            "a moved linear task" => f.Call(Taking(Owned("p", f.ValueTask)), linear),
            "a lent linear task" => f.Call(Taking(Owned("p", f.ValueTask, OwnershipKind.Borrowed)), linear),
            _ => f.Call(Taking(new Parameter("n", f.Int32)), HandBuiltModel.Literal(f.Int32, 1)),
        };

        Assert.Equal(expected, PassedTasks.Of(new FlowGraphs(), call, 0).ToString());
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true, "await __e1;")]
    [InlineData(false, "if (__e1 is { IsCompleted: false } __e3) { await __e3; }")]
    public void ATaskStartedAsAnArgumentIsHeldToItsScopesEnd(bool ignored, string release)
    {
        var callee = ignored ? Taking(pending) : Bodyless(pending);

        var emitted = EmitSuspending(Run(f.Call(callee, Started("First"))), Run(f.Call(f.Risky)));

        AssertInOrder(emitted, "var __e2 = false;", "try", "MistOwnership.Taken(__e1 = First(), ref __e2)", "Risky();", "finally", "if (__e2)", release);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true, "await t;")]
    [InlineData(false, "if (t is { IsCompleted: false } __e1) { await __e1; }")]
    public void ALocalPassedOnIsStillAwaitedAtItsScopesEnd(bool ignored, string release)
    {
        var emitted = EmitSuspending(Declare(held, Started("First")), Run(f.Call(ignored ? Taking(pending) : Bodyless(pending), Ref(held))));

        AssertInOrder(emitted, "t = First();", "try", "(t);", "finally", release);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ALocalItsCalleeStoresIsLeftToTheNewHolder()
    {
        var emitted = EmitSuspending(Declare(held, Started("First")), Run(f.Call(f.Storing(), Ref(held))));

        Assert.DoesNotContain("await", emitted, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AResultItsCalleeNeverReadsIsDroppedWithItsTask()
    {
        var local = f.Local("t", f.TaskOf(f.Shared));
        var emitted = EmitSuspending(Declare(local, Started("Open", local.Type)), Run(f.Call(Taking(new Parameter("p", local.Type)), Ref(local))));

        AssertInOrder(emitted, "Open()", "(await t)", ".Drop();");
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("ignored", "AtExit")]
    [InlineData("awaited", "None")]
    [InlineData("passed on", "None")]
    [InlineData("awaited on one path", "Guarded")]
    [InlineData("stored", "None")]
    public void AMovedLinearTaskIsCompletedOnThePathsThatStillHoldIt(string use, string expected)
    {
        var linear = Owned("p", f.ValueTask);
        Statement[] statements = use switch
        {
            "awaited" => [Run(DropOf(Ref(linear)))],
            "passed on" => [Run(f.Call(Taking(Owned("q", f.ValueTask)), Ref(linear)))],
            "awaited on one path" => [f.If(HandBuiltModel.Block(Run(DropOf(Ref(linear)))))],
            "stored" => [Run(Store(new Field("Pending", f.ValueTask, OwnershipKind.Unrestricted, default) { DeclaringType = f.Holder }, Ref(linear)))],
            _ => [],
        };
        var body = HandBuiltModel.Block(statements);
        var method = f.Function("Keep", body, linear);

        var released = DropInsertion.ReleasedParameters(method, body, LocalLifetimes.Plan(new FlowGraphs(), body, method));

        Assert.Equal(expected, released.Count == 0 ? "None" : Assert.Single(released).Release.ToString());
        Assert.Equal(expected != "None", PurityJudge.ExitDrops(new FlowGraphs(), body, method).Any(exit => exit is { Name: "p", IsAwait: true }));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void AConstructorCompletesALinearTaskItsChainDoesNotTake(bool chained, bool completes)
    {
        var linear = Owned("p", f.ValueTask);
        var type = HandBuiltModel.Class("Taker");
        var body = HandBuiltModel.Block();
        var constructor = new Constructor("Taker", type, [linear], default) { DeclaringType = type, Body = body };
        if(chained)
        {
            constructor.ChainArgumentsList.Add(Ref(linear));
        }

        Assert.Equal(completes, LocalLifetimes.Plan(new FlowGraphs(), body, constructor).ReleaseOf(linear) is not LifetimeRelease.None);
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

    private Method Taking(Parameter parameter)
    {
        return f.Function("Take", HandBuiltModel.Block(), parameter);
    }

    private Method Bodyless(Parameter parameter)
    {
        return new Method("Watch", f.Void, [parameter], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
    }

    private Field Slot()
    {
        return new Field("Pending", f.Task, OwnershipKind.Unrestricted, default) { DeclaringType = f.Holder };
    }

    private InvocationExpression Started(string name, IMistType? type = null)
    {
        var method = new Method(name, type ?? f.Task, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        return new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), [], method.ReturnType, method, [])
        {
            InAsyncContext = true,
        };
    }
}