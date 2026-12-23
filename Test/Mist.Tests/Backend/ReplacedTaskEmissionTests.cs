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

    [Theory]
    [InlineData("nothing", true)]
    [InlineData("read", false)]
    [InlineData("read in a branch", false)]
    [InlineData("captured", false)]
    public void OnlyATaskNothingCanHaveReadIsKeptOnceItHasFinished(string between, bool unread)
    {
        var declaration = Declare(held, Started("First"));
        var replacement = Assign(held, Started("Second"));
        Statement middle = between switch
        {
            "read" => Run(Ref(held)),
            "read in a branch" => f.If(HandBuiltModel.Block(Run(Ref(held)))),
            "captured" => Run(f.Lambda(HandBuiltModel.Block(Run(Ref(held))))),
            _ => Run(f.Call(f.Risky)),
        };

        Assert.Equal(unread, ReplacedTasks.Unread(declaration, [middle, Run(replacement)]).Contains(replacement));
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
        using var active = LifetimeLowering.Enter(LocalLifetimes.Plan(body));
        BodyEmitter.WithCleanupAwaits(asynchronous: true, body: null, () => emitted = Emitted(body));
        return emitted;
    }

    private InvocationExpression Started(string name)
    {
        var method = new Method(name, f.Task, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        return new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), [], f.Task, method, [])
        {
            InAsyncContext = true,
        };
    }
}