using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

/// <summary>
/// A task passed in is its caller's to await (structured-concurrency 7.7), and one stored in a parameter is the body's.
/// </summary>
[Trait("Tier", "2")]
public sealed class LentTaskEmissionTests
{
    private readonly LifetimeFragments f = new();
    private readonly LocalVariable held;

    public LentTaskEmissionTests()
    {
        held = f.Local("t", f.Task);
    }

    [Fact]
    public void ATaskStoredInAParameterIsAwaitedAndTheOnePassedInIsNot()
    {
        var parameter = new Parameter("p", f.Task);
        var emitted = EmittedMethod(Asynchronous(f.Function("Keep", HandBuiltModel.Block(Run(Store(parameter, Started("First"))), Run(f.Call(f.Risky))), parameter)));

        AssertInOrder(emitted, "var __e1 = false;", "MistOwnership.Taken(p = First(), ref __e1);", "if (__e1)", "await p;");
        Assert.DoesNotContain("List<", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATaskTheBodyReplacesInAParameterIsAwaitedUnlessItIsTheOnePassedIn(bool byReference)
    {
        var parameter = new Parameter("p", f.Task, byReference ? new ParameterModifier { IsRef = true, Direction = ByRefDirection.Ref } : default);
        var emitted = EmittedMethod(f.Function("Keep", HandBuiltModel.Block(Run(Store(parameter, Started("First"))), Run(Store(parameter, Started("Second")))), parameter));

        AssertInOrder(emitted, "var __e2 = p;", "First()", "MistTasks.Replacing<System.Threading.Tasks.Task<int>>(Second(), p, __e1, static ", ", false, __e2)", "WhenAll(__e1)");
    }

    [Fact]
    public void ATaskStoredThroughAReferenceIsLeftToTheCaller()
    {
        var parameter = new Parameter("p", f.Task, new ParameterModifier { IsRef = true, Direction = ByRefDirection.Ref });
        var emitted = EmittedMethod(f.Function("Swap", HandBuiltModel.Block(Run(Store(parameter, Started("First")))), parameter));

        Assert.Contains("p = First();", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("finally", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void ATaskACallMayDisplaceIsAwaitedWhileItRuns()
    {
        var emitted = EmitSuspending(Declare(held, Started("First")), Run(Lending(Ref(held), Started("Second"))));

        AssertInOrder(emitted, "t = First();", "Swap(ref MistTasks.Lent(ref t, __e1, static ", "), Second());", "await t;", "await MistTasks.Running(__e1);");
    }

    [Fact]
    public void ALaterArgumentThatAwaitsRecordsTheTaskInItsPlace()
    {
        var emitted = EmitSuspending(Declare(held, Started("First")), Run(Lending(Ref(held), DropOf(Started("Second")))));

        AssertInOrder(emitted, "Swap(ref t, MistTasks.Lending<int, System.Threading.Tasks.Task<int>>(await Second(), t, __e1, static ");
        Assert.DoesNotContain("MistTasks.Lent(", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void ATaskLentAndThenReturnedIsTheCallersToAwait()
    {
        var emitted = EmitSuspending(Declare(held, Started("First")), Run(Lending(Ref(held), Started("Second"))), Return(Ref(held)));

        AssertInOrder(emitted, "MistTasks.Lent(ref t, __e1", "__e1.RemoveAll(", "return t;", "await MistTasks.Running(__e1);");
        Assert.DoesNotContain("MistTasks.Lend(", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void ATaskACallLeavesInAHandedOnLocalIsAwaitedWhileItRuns()
    {
        var emitted = EmitSuspending(Declare(held, Started("First")), Run(f.Call(f.Storing(), Ref(held))), Run(Lending(Ref(held), Started("Second"))));

        AssertInOrder(emitted, "Swap(ref t, Second());", "MistTasks.Lend(t, __e1, static ", "await MistTasks.Running(__e1);");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATaskACoalescingAssignmentStoresInAParameterIsAwaitedUnlessItIsReturned(bool returned)
    {
        var parameter = new Parameter("p", f.Optional(f.Task));
        var store = new AssignmentExpression(HandBuiltModel.Node(), Ref(parameter), Started("First"), f.Task, isCoalescing: true);
        var emitted = EmittedMethod(f.Function("Keep", HandBuiltModel.Block(Run(store), returned ? Return(Ref(parameter)) : Run(f.Call(f.Risky))), parameter));

        Assert.Contains("p ??= First()", emitted, StringComparison.Ordinal);
        if(returned)
        {
            Assert.DoesNotContain("MistTasks", emitted, StringComparison.Ordinal);
            return;
        }

        AssertInOrder(emitted, "var __e2 = p;", "p ??= First()", "finally", "MistTasks.Lend(p, __e1, static ", ", __e2);", "MistTasks.Running(__e1)");
    }

    [Theory]
    [InlineData(ByRefDirection.In)]
    [InlineData(ByRefDirection.None)]
    public void ACallThatCannotReplaceTheTaskRecordsNothing(object direction)
    {
        var emitted = EmitSuspending(Declare(held, Started("First")), Run(Lending(Ref(held), Started("Second"), (ByRefDirection)direction)));

        Assert.DoesNotContain("MistTasks", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void AValueTaskIsNeverRecorded()
    {
        var local = f.Local("v", f.ValueTask);
        var lending = Lending(Ref(local), Started("Second"));

        Assert.Empty(ReplacedTasks.Owed(new FlowGraphs(), Declare(local, Started("First", f.ValueTask)), [Run(lending)], LifetimeRelease.AtExit));
        Assert.False(ReplacedTasks.OwesLast(local, local.Type, [Run(lending)], LifetimeRelease.None));
    }

    [Fact]
    public void AParameterOfALocalFunctionStartsWithNothingOwed()
    {
        var parameter = new Parameter("p", f.Task);
        var body = HandBuiltModel.Block(Run(Store(parameter, Started("First"))));
        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(new LocalFunctionStatement(f.Function("Keep", body, parameter), [new LocalVariable("p", f.Task) { Parameter = parameter }])));

        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(parameter));
        Assert.Equal(Holding.Unowned, plan.EntryOf(parameter));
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

    private static Method Asynchronous(Method method)
    {
        return new Method(method.Name, method.ReturnType, [.. method.ParametersList], method.Modifiers with { IsAsync = true }) { DeclaringType = method.DeclaringType, Body = method.Body };
    }

    private static AssignmentExpression Store(Parameter parameter, Expression value)
    {
        return new AssignmentExpression(HandBuiltModel.Node(), Ref(parameter), value, parameter.Type);
    }

    private static string EmitSuspending(params Statement[] statements)
    {
        var emitted = "";
        var body = HandBuiltModel.Block(statements);
        using var active = LifetimeLowering.Enter(LocalLifetimes.Plan(new FlowGraphs(), body));
        BodyEmitter.WithCleanupAwaits(asynchronous: true, body: null, () => emitted = Emitted(body));
        return emitted;
    }

    private InvocationExpression Lending(Expression lent, Expression next, ByRefDirection direction = ByRefDirection.Ref)
    {
        var slot = new Parameter("slot", lent.Type, new ParameterModifier { IsRef = direction is not ByRefDirection.None, Direction = direction });
        var stored = new Parameter("next", next.Type);
        return Called("Swap", f.Void, [slot, stored], direction is ByRefDirection.Ref ? HandBuiltModel.Block(Run(Store(slot, Ref(stored)))) : null, lent, next);
    }

    private InvocationExpression Started(string name, IMistType? type = null)
    {
        return Called(name, type ?? f.Task, [], body: null);
    }

    private InvocationExpression Called(string name, IMistType type, Parameter[] parameters, Block? body, params Expression[] arguments)
    {
        var method = new Method(name, type, [.. parameters], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink, Body = body };
        return new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), arguments, type, method,
            [.. parameters.Select(parameter => parameter.Type)])
        {
            InAsyncContext = true,
        };
    }
}