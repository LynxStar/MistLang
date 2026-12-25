using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

/// <summary>
/// A discarded <c>??</c> or switch in an async context awaits, as its block exits, the task it started
/// (structured-concurrency 6.1), and leaves one held elsewhere to its holder.
/// </summary>
[Trait("Tier", "2")]
public sealed class DiscardedTaskCoalesceEmissionTests
{
    private readonly LifetimeFragments f = new();

    [Fact]
    public void AChoiceOfStartedTasksIsBoundAndAwaitedAtScopeExit()
    {
        var emitted = Discarding(Started("Maybe", f.Optional(f.Task)), Started("Wait", f.Task));

        Assert.Contains("var __e1 = Maybe() ?? Wait();", emitted, StringComparison.Ordinal);
        Assert.Contains("await __e1;", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("Complete(", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, "__e1 = __e3;", "_ = kept;")]
    [InlineData(false, "if (maybe is null)", "__e1 = Wait();")]
    public void OnlyTheStartedSideFillsTheSlotAwaitedAtScopeExit(bool startsLeft, string left, string right)
    {
        var emitted = startsLeft
            ? Discarding(Started("Maybe", f.Optional(f.Task)), Ref(f.Local("kept", f.Task)))
            : Discarding(Ref(f.Local("maybe", f.Optional(f.Task))), Started("Wait", f.Task));

        Assert.Contains("System.Threading.Tasks.Task<int>? __e1 = null;", emitted, StringComparison.Ordinal);
        Assert.Contains(left, emitted, StringComparison.Ordinal);
        Assert.Contains(right, emitted, StringComparison.Ordinal);
        Assert.Contains("if (__e1 is { } __e2) { await __e2; }", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("Complete(", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OnlyTheStartingArmOfASwitchFillsTheSlotAwaitedAtScopeExit(bool nested)
    {
        var kept = Ref(f.Local("kept", f.Task));
        var started = Started("Wait", f.Task);
        var emitted = Discarding(f.Selected("switch", kept, nested ? f.Selected("switch", started, kept) : started));

        Assert.Contains("System.Threading.Tasks.Task<int>? __e1 = null;", emitted, StringComparison.Ordinal);
        Assert.Contains("__e1 = Wait();", emitted, StringComparison.Ordinal);
        Assert.Equal(nested ? 2 : 1, emitted.Split("_ = kept;").Length - 1);
        Assert.Contains("if (__e1 is { } __e2) { await __e2; }", emitted, StringComparison.Ordinal);
    }

    private string Discarding(Expression left, Expression right)
    {
        return Discarding(new CoalesceExpression(HandBuiltModel.Node(), left, right, f.Task));
    }

    private string Discarding(Expression choice)
    {
        return Emitted(HandBuiltModel.Block(Run(choice), Run(f.Call(f.Risky))));
    }

    private InvocationExpression Started(string name, IMistType type)
    {
        var method = new Method(name, type, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        return new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), [], type, method, [])
        {
            InAsyncContext = true,
        };
    }
}