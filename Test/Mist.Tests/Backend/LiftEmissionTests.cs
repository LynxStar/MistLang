using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

/// <summary>
/// How C# runs a lift (ownership-v3 Requirement 12.3), as <see cref="Mist.ProgramAnalysis.LiftOperands"/> orders it: a call
/// that takes an operand gets every operand evaluated where the lift stands, in order, through a delegate invoked there; a
/// call that only lends runs whole in its task; a completion no release can carry is made at the producer.
/// </summary>
[Trait("Tier", "2")]
public sealed class LiftEmissionTests
{
    private readonly LifetimeFragments f = new();
    private readonly Method spend;
    private readonly Method look;

    public LiftEmissionTests()
    {
        spend = new Method("Spend", f.Int32, [Tiered("t", f.Token), new Parameter("n", f.Int32)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        look = new Method("Look", f.Int32, [Tiered("t", f.Token, OwnershipKind.Frozen)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
    }

    [Fact]
    public void ALiftWhoseCallTakesAnOperandEvaluatesEveryOperandAtTheLiftInOrder()
    {
        var e = f.Local("e");
        var n = f.Local("n", f.Int32);
        var t = f.Local("t", f.Task);
        var body = HandBuiltModel.Block(Declare(e, f.New(1)), Declare(n, HandBuiltModel.Literal(f.Int32, 5)), Declare(t, Lift(f.Call(spend, Ref(e), Ref(n)))));

        var emitted = Emitted(body);

        Assert.Matches(@"\(\(System\.Func<.+>\)\(\((__e\d+), (__e\d+)\) => System\.Threading\.Tasks\.Task\.Run\(\(\) => Sink\.Spend\(\1, \2\)\)\)\)\(.*e.*, n\)", emitted);
    }

    [Fact]
    public void AConstantOperandOfATakingLiftKeepsItsConversionToTheParameterInTheTask()
    {
        var e = f.Local("e");
        var t = f.Local("t", f.Task);
        var body = HandBuiltModel.Block(Declare(e, f.New(1)), Declare(t, Lift(f.Call(spend, Ref(e), HandBuiltModel.Literal(f.Int32, 5)))));

        Assert.Matches(@"\(\(System\.Func<Token, .+>\)\(\((__e\d+)\) => System\.Threading\.Tasks\.Task\.Run\(\(\) => Sink\.Spend\(\1, 5\)\)\)\)\(.*e.*\)", Emitted(body));
    }

    [Fact]
    public void ALiftWhoseCallOnlyLendsRunsTheCallInItsTask()
    {
        var e = f.Local("e");
        var t = f.Local("t", f.Task);
        var body = HandBuiltModel.Block(Declare(e, f.New(1)), Declare(t, Lift(f.Call(look, Ref(e)))));

        var emitted = Emitted(body);

        Assert.Contains("System.Threading.Tasks.Task.Run(() => Sink.Look(e))", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("System.Func<", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("a holder declared without a value")]
    [InlineData("a lender installed by with")]
    [InlineData("a lease of a value no scope holds")]
    public void ATaskWhoseCompletionNoReleaseCanCarryIsSettledWhereItIsMade(string shape)
    {
        var e = f.Local("e");
        var t = f.Local("t", f.Task);
        var lends = Run(Assign(t, Lift(f.Call(look, Ref(e)))));
        var body = shape switch
        {
            "a holder declared without a value" => HandBuiltModel.Block(Declare(t, null), HandBuiltModel.Block(Declare(e, f.New(1)), lends), Run(DropOf(Ref(t)))),
            "a lender installed by with" => HandBuiltModel.Block(Declare(t, Lift(f.Call(f.Risky))), With(f.New(1), HandBuiltModel.Block(lends), e), Run(f.Call(f.Risky))),
            _ => HandBuiltModel.Block(Declare(t, Lift(f.Call(f.Risky))), new IfStatement(f.Is(f.New(1), e), HandBuiltModel.Block(lends), null, conditionBinds: true), Run(f.Call(f.Risky))),
        };

        using var pending = PendingTasks.Enter([], [(body, null)], new([]));

        Assert.Contains(" = (await MistTasks.SettleAsync(System.Threading.Tasks.Task.Run(() => Sink.Look(e))));", Emitted(body), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("a holder declared without a value that its plan guards")]
    [InlineData("a holder declared inside the with block")]
    public void ATaskItsLendersReleaseCompletesIsNotSettled(string shape)
    {
        var e = f.Local("e");
        var t = f.Local("t", f.Task);
        var lift = Lift(f.Call(look, Ref(e)));
        var body = shape == "a holder declared without a value that its plan guards"
            ? HandBuiltModel.Block(Declare(t, null), HandBuiltModel.Block(Declare(e, f.New(1)), Run(Assign(t, lift)), Run(f.Call(f.Risky))), Run(f.Call(f.Risky)))
            : HandBuiltModel.Block(With(f.New(1), HandBuiltModel.Block(Declare(t, lift), Run(f.Call(f.Risky))), e), Run(f.Call(f.Risky)));

        using var pending = PendingTasks.Enter([], [(body, null)], new([]));
        var emitted = Emitted(body);

        Assert.DoesNotContain("MistTasks.Settle", emitted, StringComparison.Ordinal);
        Assert.Matches(shape == "a holder declared inside the with block" ? @"await t;[\s\S]*e\.Drop\(\);" : @"if \(__e\d+\) \{ await t; \} e\.Drop\(\);", emitted);
    }

    private AsyncExpression Lift(Expression call)
    {
        return new AsyncExpression(HandBuiltModel.Node(), call, f.Task, isLift: true);
    }
}