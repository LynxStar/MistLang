using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

/// <summary>
/// How C# keeps ownership-v3 Requirement 12.2, as <see cref="PendingTasks"/> decides it: a sync context settles a lending
/// producer it does not await, a relevant task still lent a value completes before that value is released, an async
/// member takes a <c>readonly ref</c> owned value by value, and a lambda completes the task a delegate call hands it.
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

    [Fact]
    [Trait("Tier", "1")]
    public void MistTasksSettlesEachTaskKindAndYieldsIt()
    {
        var writer = new CSharpWriter();
        TaskCombinators.Emit(writer);
        var text = writer.ToString();

        Assert.Contains("public static System.Threading.Tasks.Task<T> Settle<T>(System.Threading.Tasks.Task<T> task) { task.GetAwaiter().GetResult(); return task; }", text, StringComparison.Ordinal);
        Assert.Contains("public static async System.Threading.Tasks.Task<System.Threading.Tasks.Task<T>> SettleAsync<T>(System.Threading.Tasks.Task<T> task) { await task; return task; }", text, StringComparison.Ordinal);
        Assert.Contains("SettleAsync(System.Threading.Tasks.ValueTask task)", text, StringComparison.Ordinal);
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

        using var pending = PendingTasks.Enter([], [body], new([]));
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

        using var pending = PendingTasks.Enter([], [body], new([]));

        Assert.Equal([t], PendingTasks.HoldersOf(e));
        Assert.Matches(@"await t; e\.Drop\(\);", Emitted(body));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true)]
    [InlineData(false)]
    public void ALambdaCompletesTheLinearTaskADelegateCallHandsIt(bool linear)
    {
        var j = f.Local("j", linear ? f.ValueTask : f.Task);
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [j], HandBuiltModel.Literal(f.Int32, 0), null, false, f.Model.Interner.GetOrCreateFunctionType([j.Type], f.Int32));
        var body = HandBuiltModel.Block(Run(lambda));

        Assert.Equal(linear ? LifetimeRelease.AtExit : LifetimeRelease.None, LocalLifetimes.Plan(body).ReleaseOf(j));
        Assert.Equal(linear, Emitted(body).Contains("MistTasks.Complete(j);", StringComparison.Ordinal));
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