using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;
using static Mist.Tests.Helpers.PendingTaskFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// ownership-v3 Requirement 12.3 over hand-built bodies, across the capture rule and the flow: a lift or an async block uses
/// an owned value of its enclosing scope as an operand its task lends, the lender stays lent until the task completes, an
/// operand the lift's call takes is moved at the lift, and anything else is a capture. Each program reports once.
/// </summary>
[Trait("Tier", "2")]
public sealed class AsyncCaptureTests
{
    private readonly PendingTaskFragments f = new();
    private readonly LocalVariable e;
    private readonly Method measure;
    private readonly Method consume;

    public AsyncCaptureTests()
    {
        e = Local("e", f.Owned.Engine, infers: true);
        measure = Static("Measure", f.Owned.Int32, Tiered("e", f.Owned.Engine, OwnershipKind.Borrowed));
        consume = Static("Consume", f.Owned.Int32, Tiered("e", f.Owned.Engine, OwnershipKind.Owned));
    }

    [Fact]
    public void AnOperandALiftTakesIsMovedAtTheLift()
    {
        var found = Judged(Declare(e, New(f.Owned.Engine)), Declare(Local("t", f.Task), Lift(Call(consume, Ref(e)))), Run(CallOn(Ref(e, 37), f.Owned.Rev, 37)));

        AssertAt37(found, "MIST0227");
    }

    [Fact]
    public void ALenderALiftBorrowsIsLentUntilItsTaskIsAwaited()
    {
        var t = Local("t", f.Task);

        AssertAt37(Judged(Declare(e, New(f.Owned.Engine)), Declare(t, Lift(Call(measure, Ref(e)))), Run(CallOn(Ref(e, 37), f.Owned.Rev, 37)), Run(f.Await(Ref(t)))), "MIST0229");
    }

    [Fact]
    public void ALenderIsFreeOnceTheTaskOfItsLiftIsAwaited()
    {
        var t = Local("t", f.Task);

        Assert.Empty(Judged(Declare(e, New(f.Owned.Engine)), Declare(t, Lift(Call(measure, Ref(e)))), Run(f.Await(Ref(t))), Run(Call(consume, Ref(e)))));
    }

    [Fact]
    public void AnAsyncBlockLendsEachLenderOfItsCallsUntilItsTaskIsAwaited()
    {
        var t = Local("t", f.Task);
        var block = Block(Run(Call(measure, Ref(e))), Run(CallOn(Ref(e), f.Owned.Rev)));

        AssertAt37(Judged(Declare(e, New(f.Owned.Engine)), Declare(t, block), Run(CallOn(Ref(e, 37), f.Owned.Rev, 37)), Run(f.Await(Ref(t)))), "MIST0229");
    }

    [Fact]
    public void AnAsyncBlockMayLendOneLenderTwice()
    {
        var t = Local("t", f.Task);

        Assert.Empty(Judged(Declare(e, New(f.Owned.Engine)), Declare(t, Block(Run(Call(measure, Ref(e))), Run(Call(measure, Ref(e))))), Run(f.Await(Ref(t)))));
    }

    [Fact]
    public void ALiftMayLendALeaseParameter()
    {
        var b = Bound(Tiered("b", f.Owned.Engine, OwnershipKind.Borrowed));
        var t = Local("t", f.Task);

        Assert.Empty(Judged(Declare(t, Lift(Call(measure, Ref(b)))), Run(f.Await(Ref(t)))));
    }

    [Fact]
    public void ALiftOfABareCallLendsThisUntilItsTaskIsAwaited()
    {
        var look = f.Owned.Method(f.Owned.Engine, "Look", ThisTier.Borrowed);
        var t = Local("t", f.Task);
        var member = f.Owned.Body(f.Owned.Engine, "Run", ThisTier.Borrowed, Declare(t, Lift(Call(look))), Run(CallOn(new ThisExpression(HandBuiltModel.Node(37), f.Owned.Engine), f.Owned.Rev, 37)), Run(f.Await(Ref(t))));

        AssertAt37(f.Owned.Model.Analyze(new OwnershipAnalyzer(), member.Body!, member: member), "MIST0229");
        Assert.Empty(f.Owned.Model.Analyze(new EscapeAnalyzer(), member.Body!, owner: f.Owned.Engine, member: member));
    }

    [Fact]
    public void ALiftWhoseCallReadsAFieldOfThisCapturesThis()
    {
        var twice = Static("Twice", f.Owned.Int32, Tiered("n", f.Owned.Int32, OwnershipKind.Unrestricted));
        var lift = Lift(Call(twice, Read(f.Owned.Rpm)), 37);
        var member = f.Owned.Body(f.Owned.Engine, "Run", ThisTier.Borrowed, Declare(Local("t", f.Task), lift));

        AssertAt37(
            [.. f.Owned.Model.Analyze(new EscapeAnalyzer(), member.Body!, owner: f.Owned.Engine, member: member),
                .. f.Owned.Model.Analyze(new HandOutAnalyzer(), member.Body!, owner: f.Owned.Engine, member: member)], "MIST0269");
    }

    [Fact]
    public void ALiftThatStillLendsCannotBeReturned()
    {
        var returned = Lift(Call(measure, Ref(e)), 37);

        AssertAt37(Judged(Declare(e, New(f.Owned.Engine)), new ReturnStatement(returned, f.Task)), "MIST0601");
    }

    [Fact]
    public void AnAsyncBlockCannotLendACallWhoseTaskLeavesIt()
    {
        var returned = new ReturnStatement(Invoke(f.Work, inAsync: true, Ref(e, 37)), f.Task);
        var block = new AsyncBlockExpression(HandBuiltModel.Node(), HandBuiltModel.Block(returned), f.TaskOf(f.Task), isValueTask: false);

        var found = Judged(Declare(e, New(f.Owned.Engine)), Declare(Local("t", block.Type), block));

        Assert.Equal(["MIST0601", "MIST0269"], found.Select(diagnostic => diagnostic.Number.Value));
        AssertAt37([.. found.Where(diagnostic => diagnostic.Number.Value == "MIST0269")], "MIST0269");
    }

    private AsyncExpression Lift(Expression call, int offset = 0)
    {
        return new AsyncExpression(HandBuiltModel.Node(offset), call, f.Task, isLift: true);
    }

    private AsyncBlockExpression Block(params Statement[] statements)
    {
        return new AsyncBlockExpression(HandBuiltModel.Node(), HandBuiltModel.Block(statements), f.Task, isValueTask: false);
    }

    private IReadOnlyList<Diagnostic> Judged(params Statement[] statements)
    {
        var body = HandBuiltModel.Block(statements);
        return [.. f.Owned.Model.Analyze(new OwnershipAnalyzer(), body), .. f.Owned.Model.Analyze(new EscapeAnalyzer(), body)];
    }

    private static void AssertAt37(IReadOnlyList<Diagnostic> found, string number)
    {
        var diagnostic = Assert.Single(found);
        Assert.Equal(number, diagnostic.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
    }
}