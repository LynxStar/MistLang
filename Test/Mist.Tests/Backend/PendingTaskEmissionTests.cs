using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

/// <summary>
/// How C# keeps ownership-v3 Requirement 12.2, as <see cref="PendingTasks"/> decides it: a sync context settles a lending
/// producer it does not await, a relevant task still lent a value completes before that value is released, an async
/// member takes a <c>readonly ref</c> owned value by value.
/// </summary>
public sealed class PendingTaskEmissionTests
{
    private readonly LifetimeFragments f = new();
    private readonly Method work;
    private readonly Method idle;

    public PendingTaskEmissionTests()
    {
        work = Async("Work", Tiered("e", f.Token, OwnershipKind.Borrowed));
        idle = Async("Idle");
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("public static System.Threading.Tasks.Task Settle(System.Threading.Tasks.Task task) { task.GetAwaiter().GetResult(); return task; }")]
    [InlineData("public static System.Threading.Tasks.Task<T> Settle<T>(System.Threading.Tasks.Task<T> task) { task.GetAwaiter().GetResult(); return task; }")]
    [InlineData("public static System.Threading.Tasks.ValueTask Settle(System.Threading.Tasks.ValueTask task) { task.AsTask().GetAwaiter().GetResult(); return default; }")]
    [InlineData("public static System.Threading.Tasks.ValueTask<T> Settle<T>(System.Threading.Tasks.ValueTask<T> task) => new(task.AsTask().GetAwaiter().GetResult());")]
    [InlineData("public static async System.Threading.Tasks.Task<System.Threading.Tasks.Task> SettleAsync(System.Threading.Tasks.Task task) { await task; return task; }")]
    [InlineData("public static async System.Threading.Tasks.Task<System.Threading.Tasks.Task<T>> SettleAsync<T>(System.Threading.Tasks.Task<T> task) { await task; return task; }")]
    [InlineData("public static async System.Threading.Tasks.Task<System.Threading.Tasks.ValueTask> SettleAsync(System.Threading.Tasks.ValueTask task) { await task; return default; }")]
    [InlineData("public static async System.Threading.Tasks.Task<System.Threading.Tasks.ValueTask<T>> SettleAsync<T>(System.Threading.Tasks.ValueTask<T> task) => new(await task);")]
    public void MistTasksSettlesEachTaskKindAndYieldsIt(string settle)
    {
        var writer = new CSharpWriter();
        TaskCombinators.Emit(writer);

        Assert.Contains(settle, writer.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true, "Token e", "")]
    [InlineData(false, "ref readonly Token e", "in ")]
    public void AnAsyncMemberTakesAReadonlyRefOwnedValueByValue(bool isAsync, string declared, string passed)
    {
        var engine = HandBuiltModel.OwnedClass("Token");
        var parameter = new Parameter("e", engine, new ParameterModifier(IsReadonly: true, IsRef: true, OwnershipKind.Unrestricted, ByRefDirection.In));
        var method = new Method("Look", f.Task, [parameter], new MemberModifiers { IsStatic = true, IsAsync = isAsync });

        using var pending = PendingTasks.Enter([method], [], new([engine]));

        Assert.Equal(declared, ParameterEmitter.Emit([parameter], new DiagnosticBag()));
        Assert.Equal(passed, ArgumentKeywords.For(parameter));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true, "(await MistTasks.SettleAsync(Sink.Work(e)))")]
    [InlineData(false, null)]
    public void ASyncContextSettlesALendingProducerItDoesNotAwait(bool lends, string? settled)
    {
        var e = f.Local("e");
        var t = f.Local("t", f.Task);
        var produced = Invoke(lends ? work : idle, lends ? [Ref(e)] : []);
        var body = HandBuiltModel.Block(Declare(e, f.New(1)), Declare(t, produced));

        using var pending = PendingTasks.Enter([], [(body, null)], new([]));
        var emitted = Emitted(body);

        Assert.Equal(settled is not null, PendingTasks.Settles(produced));
        Assert.True(settled is not null == emitted.Contains("MistTasks.Settle", StringComparison.Ordinal), emitted);
        Assert.True(settled is null || emitted.Contains(settled, StringComparison.Ordinal));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ARelevantTaskStillLentAValueCompletesBeforeTheValueIsDropped()
    {
        var e = f.Local("e");
        var t = f.Local("t", f.Task);
        var inner = HandBuiltModel.Block(Declare(e, f.New(1)), Run(Assign(t, Invoke(work, inAsync: true, Ref(e)))), Run(f.Call(f.Risky)));
        var body = HandBuiltModel.Block(Declare(t, Invoke(idle, inAsync: true)), inner, Run(f.Call(f.Risky)));

        using var pending = PendingTasks.Enter([], [(body, null)], new([]));

        Assert.Equal([t], PendingTasks.HoldersOf(e));
        Assert.Matches(@"if \(__e\d+\) \{ await t; \} e\.Drop\(\);", Emitted(body));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("no initializer")]
    [InlineData("move")]
    [InlineData("swap")]
    public void AnOuterHolderTheTaskReachesCompletesItBeforeTheLenderIsDropped(string reached)
    {
        var e = f.Local("e");
        var t = f.Local("t", f.Task);
        var u = f.Local("u", f.Task);
        Statement[] lends = reached switch
        {
            "no initializer" => [Run(Assign(t, Invoke(work, inAsync: true, Ref(e))))],
            "move" => [Declare(u, Invoke(work, inAsync: true, Ref(e))), Run(Assign(t, Ref(u)))],
            _ => [Declare(u, Invoke(work, inAsync: true, Ref(e))), Run(new SwapExpression(HandBuiltModel.Node(), Ref(t), Ref(u), f.Void))],
        };
        var inner = HandBuiltModel.Block([Declare(e, f.New(1)), .. lends, Run(f.Call(f.Risky))]);
        var body = HandBuiltModel.Block(Declare(t, reached == "no initializer" ? null : Invoke(idle, inAsync: true)), inner, Run(f.Call(f.Risky)));

        using var pending = PendingTasks.Enter([], [(body, null)], new([]));

        Assert.Equal([t], PendingTasks.HoldersOf(e));
        Assert.Matches(@"(if \(__e\d+\) \{ )?await t;( \})? e\.Drop\(\);", Emitted(body));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("for initializer holder")]
    [InlineData("for initializer lender")]
    [InlineData("split lender")]
    [InlineData("pattern lender")]
    public void AHolderOrLenderDeclaredOutsideABlockStatementCompletesTheTaskFirst(string declared)
    {
        var e = f.Local("e");
        var t = f.Local("t", f.Task);
        var lends = Run(Assign(t, Invoke(work, inAsync: true, Ref(e))));
        var x = f.Local("x");
        var moves = new IsPatternExpression(HandBuiltModel.Node(), Ref(x), new TypeTestPattern(HandBuiltModel.Node(), f.Token, e) { MovesScrutinee = true }, f.Boolean);
        var body = declared switch
        {
            "for initializer holder" => HandBuiltModel.Block(f.For(Declare(t, Invoke(idle, inAsync: true)), HandBuiltModel.Block(Declare(e, f.New(1)), lends, Run(f.Call(f.Risky))))),
            "for initializer lender" => HandBuiltModel.Block(Declare(t, Invoke(idle, inAsync: true)), f.For(Declare(e, f.New(1)), HandBuiltModel.Block(lends, Run(f.Call(f.Risky))))),
            "split lender" => HandBuiltModel.Block(
                Declare(t, Invoke(idle, inAsync: true)), new TupleDeconstructionStatement([e, f.Local("k", f.Int32)], f.Tuple(f.New(1), HandBuiltModel.Literal(f.Int32, 1))), lends, Run(f.Call(f.Risky))),
            _ => HandBuiltModel.Block(Declare(x, f.New(1)), Declare(t, Invoke(idle, inAsync: true)), new IfStatement(moves, HandBuiltModel.Block(lends, Run(f.Call(f.Risky))), null, conditionBinds: true)),
        };

        using var pending = PendingTasks.Enter([], [(body, null)], new([]));

        Assert.Equal([t], PendingTasks.HoldersOf(e));
        Assert.Matches(@"(if \(__e\d+\) \{ )?await t;( \})? e\.Drop\(\);", Emitted(body));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void APatternVariableThatLeavesItsScrutineeInPlaceLendsTheScrutinee()
    {
        var x = f.Local("x");
        var k = f.Local("k");
        var t = f.Local("t", f.Task);
        var inner = HandBuiltModel.Block(Declare(x, f.New(1)), new IfStatement(f.Is(Ref(x), k), HandBuiltModel.Block(Run(Assign(t, Invoke(work, inAsync: true, Ref(k))))), null, conditionBinds: true));
        var body = HandBuiltModel.Block(Declare(t, Invoke(idle, inAsync: true)), inner, Run(f.Call(f.Risky)));

        using var pending = PendingTasks.Enter([], [(body, null)], new([]));

        Assert.Equal([t], PendingTasks.HoldersOf(x));
        Assert.Matches(@"if \(__e\d+\) \{ await t; \} x\.Drop\(\);", Emitted(body));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void AParameterHolderOrLenderCompletesTheTaskBeforeTheLenderIsDropped(bool lenderIsParameter)
    {
        var held = Owned("t", f.Task, OwnershipKind.Unrestricted);
        var t = new LocalVariable("t", f.Task) { Parameter = held };
        var lender = Tiered("e", f.Token);
        var e = lenderIsParameter ? new LocalVariable("e", f.Token) { Parameter = lender, Ownership = OwnershipKind.Owned } : f.Local("e");
        Statement[] statements = [.. lenderIsParameter ? [] : new Statement[] { Declare(e, f.New(1)) }, Run(Assign(t, Invoke(work, inAsync: true, Ref(e)))), Run(f.Call(f.Risky))];
        var method = new Method("Run", f.Void, lenderIsParameter ? [held, lender] : [held], new MemberModifiers { IsStatic = true, IsAsync = true })
        {
            DeclaringType = f.Sink,
            Body = HandBuiltModel.Block(statements),
            DeclarationNode = HandBuiltModel.Node(),
        };

        using var pending = PendingTasks.Enter([method], [(method.Body!, null)], new([]));

        Assert.Equal([t], PendingTasks.HoldersOf(lenderIsParameter ? lender : e));
        Assert.Matches(@"(if \(__e\d+\) \{ )?await t;( \})? e\.Drop\(\);", EmittedMethod(method));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("an unnamed construction", true)]
    [InlineData("an unnamed construction", false)]
    [InlineData("a local the with takes", true)]
    [InlineData("a local the with takes", false)]
    public void ATaskLentAValueAWithReleasesIsSettledBeforeTheReleaseWhenItsHolderOutlivesTheWith(string installed, bool heldOutside)
    {
        var e = f.Local("e");
        var t = f.Local("t", f.Task);
        var reads = Async("Reads");
        reads.ContextBindingsList.Add(new ContextBinding(f.Token, "c"));
        var unnamed = installed == "an unnamed construction";
        var produced = unnamed ? Invoke(reads, inAsync: true) : Invoke(work, inAsync: true, Ref(e));
        var scope = new WithBlockStatement(unnamed ? f.New(1) : Ref(e), HandBuiltModel.Block(heldOutside ? Run(Assign(t, produced)) : Declare(t, produced), Run(f.Call(f.Risky))));
        Statement[] statements = [.. unnamed ? [] : new Statement[] { Declare(e, f.New(1)) }, .. heldOutside ? new Statement[] { Declare(t, Invoke(idle, inAsync: true)) } : [], scope];
        var body = HandBuiltModel.Block(statements);

        using var graphs = FlowGraphs.Enter(new FlowGraphs { Reads = ContextReads.Of(new AnalysisScope([], [new SourceRoot(body, null, MistAssembly.Synthetic, null)], [], []), f.Model.Interner, new([])) });
        using var pending = PendingTasks.Enter([], [(body, null)], new([]));

        Assert.Equal(heldOutside, PendingTasks.Settles(produced));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ATaskLentTheValueAReaderHoldsFromItsCallerIsNotSettledByTheLowering()
    {
        var t = f.Local("t", f.Task);
        var reads = Async("Reads");
        reads.ContextBindingsList.Add(new ContextBinding(f.Token, "c"));
        var produced = Invoke(reads, inAsync: true);
        var body = HandBuiltModel.Block(Declare(t, Invoke(idle, inAsync: true)), Run(Assign(t, produced)), Run(f.Call(f.Risky)));
        var mid = new Method("Mid", f.Void, [], new MemberModifiers { IsStatic = true, IsAsync = true }) { DeclaringType = f.Sink, Body = body, DeclarationNode = HandBuiltModel.Node() };
        mid.ContextBindingsList.Add(new ContextBinding(f.Token, "c"));

        var summary = ContextReads.Of(new AnalysisScope([], [new SourceRoot(body, f.Sink, MistAssembly.Synthetic, mid)], [], []), f.Model.Interner, new([]));
        using var graphs = FlowGraphs.Enter(new FlowGraphs { Reads = summary });
        using var pending = PendingTasks.Enter([mid], [(body, null)], new([]));

        Assert.True(summary.HoldsForItsCall(Assert.Single(summary.ArgumentsOf(produced)).Argument));
        Assert.False(PendingTasks.Settles(produced));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ABodyThatCannotAwaitSettlesALendingProducerByBlocking()
    {
        var e = f.Local("e");
        var t = f.Local("t", f.Task);
        var body = HandBuiltModel.Block(Declare(e, f.New(1)), Declare(t, Invoke(work, Ref(e))));
        var method = new Method("Run", f.Void, [new Parameter("n", f.Int32, new ParameterModifier(IsReadonly: false, IsRef: true, OwnershipKind.Unrestricted))], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = f.Sink,
            Body = body,
            DeclarationNode = HandBuiltModel.Node(),
        };

        using var pending = PendingTasks.Enter([method], [(body, null)], new([]));

        Assert.True(TaskReleases.OwesAwait(body, method));
        Assert.Contains("MistTasks.Settle(Sink.Work(e))", EmittedMethod(method), StringComparison.Ordinal);
    }

    private Method Async(string name, params Parameter[] parameters)
    {
        return new Method(name, f.Task, [.. parameters], new MemberModifiers { IsStatic = true, IsAsync = true }) { DeclaringType = f.Sink };
    }

    private InvocationExpression Invoke(Method method, params Expression[] arguments)
    {
        return Invoke(method, inAsync: false, arguments);
    }

    private InvocationExpression Invoke(Method method, bool inAsync, params Expression[] arguments)
    {
        var call = f.Call(method, arguments);
        return new InvocationExpression(call.Node, call.Receiver, call.Arguments, call.Type, method, call.ParameterTypes) { InAsyncContext = inAsync };
    }
}