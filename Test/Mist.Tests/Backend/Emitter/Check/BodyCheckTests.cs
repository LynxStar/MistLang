using Mist.Backends.CSharpTranspiler.Emitter.Check;
using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Requests;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Backend.Emitter.Check;

[Trait("Tier", "1")]
public sealed class BodyCheckTests
{
    private readonly LifetimeFragments f = new();

    private readonly Parameter choice;

    private readonly LoweredLocal chosen;

    private readonly LocalDeclarationStatement held;

    private readonly LoweredLocal a;

    public BodyCheckTests()
    {
        choice = new Parameter("choice", f.Boolean);
        chosen = new LoweredLocal("choice", f.Boolean, LoweredLocalKind.Parameter, choice);
        held = LifetimeFragments.Declare(f.Local("a"), f.New(1));
        a = new LoweredLocal("a", f.Token, LoweredLocalKind.Declared, held.Local);
    }

    private static LoweredBlock Steps(params LoweredStatement[] steps)
    {
        var block = new LoweredBlock(null);
        block.Statements.AddRange(steps);
        return block;
    }

    private BodyRequest Request(LifetimePlan? plan = null, Method? method = null)
    {
        method ??= f.Function("Probe", Block(), choice);
        return TestRequests.Create(method, method.Body!, TypeSubstitution.Empty, plan ?? LifetimePlan.Empty, new([]), f.Boolean, f.Int32);
    }

    private IReadOnlyList<BodyFinding> Findings(LoweredBlock block, LifetimePlan? plan = null)
    {
        var request = Request(plan);
        return BodyCheck.Findings(request, new LoweredBody(request.Body, [chosen], null, block, new BodyReferences([], [], [])));
    }

    private LifetimePlan Owing(Expression? handedOn = null)
    {
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement> { [held.Local] = held });
        plan.Owe(held.Local);
        if(handedOn is not null)
        {
            plan.Mark(handedOn, held.Local, false);
        }

        return plan;
    }

    private Declare Made()
    {
        var one = new LoweredArgument(new Constant(null, 1, f.Int32), ArgumentPassing.Value, null);
        return new Declare(held, a, new Construct(held.Initializer, f.Token, f.Token.ConstructorsList[0], [one]));
    }

    private Declare Risked(string name = "risked")
    {
        return new Declare(null, Temporary(name), new Call(null, MethodKey.Plain(f.Risky), null, [], f.Int32));
    }

    private LoweredLocal Temporary(string name, bool truth = false)
    {
        return new LoweredLocal(name, truth ? f.Boolean : f.Int32, LoweredLocalKind.Temporary, null);
    }

    private Release Ends()
    {
        return new Release(held, new LocalPlace(held, a));
    }

    private Branch When(params LoweredStatement[] steps)
    {
        return new Branch(null, new LocalValue(null, chosen), Steps(steps), null);
    }

    private static void Breaks(BodyRule rule, string detail, IReadOnlyList<BodyFinding> findings)
    {
        var finding = Assert.Single(findings);
        Assert.Equal(rule, finding.Rule);
        Assert.Contains(detail, finding.Detail);
    }

    [Fact]
    public void AReleaseOnlyAtTheEndAndBeforeAReturnIsSkippedWhenACallThrows()
    {
        var body = Steps(Made(), Risked(), When(Ends(), new Return(null, null)), Ends());

        Breaks(BodyRule.ReleasedExactlyOnce, "a is not released when a step throws", Findings(body, Owing()));
    }

    [Fact]
    public void CleanupOnEveryWayOutReleasesOnceOnEachOfThem()
    {
        var during = Steps(Risked(), When(new Return(null, null)));
        var body = Steps(Made(), new OnExit(held, during, Steps(Ends())));

        Assert.Empty(Findings(body, Owing()));
    }

    [Theory]
    [InlineData("where its scope ends")]
    [InlineData("when a step returns")]
    [InlineData("when a step breaks out of the loop")]
    [InlineData("when a step continues the loop")]
    [InlineData("when a step throws")]
    public void EachWayOutOfTheScopeOwesTheRelease(string way)
    {
        LoweredStatement? leaves = way switch
        {
            "when a step returns" => When(new Return(null, null)),
            "when a step breaks out of the loop" => When(new Break(null)),
            "when a step continues the loop" => When(new Continue(null)),
            "when a step throws" => Risked(),
            _ => null,
        };
        var skipping = leaves is null ? Steps(Made(), When(Ends())) : Steps(Made(), leaves, Ends());
        var covering = Steps(Made(), new OnExit(held, leaves is null ? Steps() : Steps(leaves), Steps(Ends())));

        Breaks(BodyRule.ReleasedExactlyOnce, $"a is not released {way}", Findings(Steps(new Loop(null, Steps(skipping, new Break(null)))), Owing()));
        Assert.Empty(Findings(Steps(new Loop(null, Steps(covering, new Break(null)))), Owing()));
    }

    [Fact]
    public void AFlaggedReleaseCountsWhenThePathThatHandsTheValueOnClearsTheFlag()
    {
        var handedOn = LifetimeFragments.Ref(held.Local);
        var owns = new LoweredLocal("owns", f.Boolean, LoweredLocalKind.OwnershipFlag, held.Local);
        var flag = new Declare(held.Local, owns, new Copy(held.Local, new Constant(held.Local, true, f.Boolean)));
        var clears = new Store(handedOn, new LocalPlace(handedOn, owns), new Constant(handedOn, false, f.Boolean));
        var during = Steps(Risked(), When(clears, new Return(null, new LocalValue(handedOn, a))));
        var cleanup = Steps(new Branch(held, new LocalValue(held, owns), Steps(Ends()), null));
        var body = Steps(Made(), flag, new OnExit(held, during, cleanup));

        Assert.Empty(Findings(body, Owing(handedOn)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AThrowInTheCalleeSeesTheTransferEvenWhenCleanupWouldBalanceTheCaller(bool late)
    {
        var input = LifetimeFragments.Ref(held.Local);
        var call = f.Call(f.Take, input);
        var exits = new LifetimeExits();
        exits.Fail(call, System.Collections.Immutable.ImmutableDictionary<object, Holding>.Empty.Add(held.Local, Holding.Unowned), null);
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement> { [held.Local] = held }) { Exits = exits };
        plan.Owe(held.Local);
        plan.Mark(input, held.Local, false);
        var owns = new LoweredLocal("owns", f.Boolean, LoweredLocalKind.OwnershipFlag, held.Local);
        var flag = new Declare(held.Local, owns, new Copy(held.Local, new Constant(held.Local, true, f.Boolean)));
        var clears = new Store(input, new LocalPlace(input, owns), new Constant(input, false, f.Boolean));
        var arg = new LoweredArgument(new LocalValue(input, a), ArgumentPassing.Value, f.Take.ParametersList[0]);
        var invoke = new Evaluate(call, new Call(call, MethodKey.Plain(f.Take), null, [arg], f.Void));
        var during = late ? Steps(invoke, clears) : Steps(clears, invoke);
        var cleanup = Steps(new Branch(held, new LocalValue(held, owns), Steps(Ends()), null));
        var findings = Findings(Steps(Made(), flag, new OnExit(held, during, cleanup)), plan);

        if(late)
        {
            Breaks(BodyRule.ReleasedExactlyOnce, "ownership of a disagrees", findings);
        }
        else
        {
            Assert.Empty(findings);
        }
    }

    [Fact]
    public void AValueHandedOnOnSomePathsMustBeReleasedUnderItsFlag()
    {
        var handedOn = LifetimeFragments.Ref(held.Local);
        var during = Steps(When(new Return(null, new LocalValue(handedOn, a))));
        var body = Steps(Made(), new OnExit(held, during, Steps(Ends())));

        Breaks(BodyRule.ReleasedExactlyOnce, "a is released without a test of its ownership flag", Findings(body, Owing(handedOn)));
    }

    [Fact]
    public void AFlagClearedWhereTheRequestMarksNoHandOffIsRejected()
    {
        var handedOn = LifetimeFragments.Ref(held.Local);
        var elsewhere = LifetimeFragments.Ref(held.Local);
        var owns = new LoweredLocal("owns", f.Boolean, LoweredLocalKind.OwnershipFlag, held.Local);
        var flag = new Declare(held.Local, owns, new Copy(held.Local, new Constant(held.Local, true, f.Boolean)));
        var clears = new Store(elsewhere, new LocalPlace(elsewhere, owns), new Constant(elsewhere, false, f.Boolean));
        var cleanup = Steps(new Branch(held, new LocalValue(held, owns), Steps(Ends()), null));
        var body = Steps(Made(), flag, new OnExit(held, Steps(clears), cleanup));

        Breaks(BodyRule.ReleasedExactlyOnce, "owns is written where the request marks no change of owner", Findings(body, Owing(handedOn)));
    }

    [Fact]
    public void ASecondReleaseOnOnePathIsRejected()
    {
        var during = Steps(When(Ends(), new Return(null, null)));
        var body = Steps(Made(), new OnExit(held, during, Steps(Ends())));

        Breaks(BodyRule.ReleasedExactlyOnce, "a is released twice on one path", Findings(body, Owing()));
    }

    [Fact]
    public void AnOwedValueWithNoReleaseAnywhereIsRejected()
    {
        Breaks(BodyRule.ReleasedExactlyOnce, "a is never released", Findings(Steps(Made()), Owing()));
    }

    [Fact]
    public void AReleaseTheRequestDoesNotOweIsRejected()
    {
        var body = Steps(Made(), Ends());

        Breaks(BodyRule.ReleasedExactlyOnce, "a is released though the request owes no release there", Findings(body));
    }

    [Fact]
    public void ALocalGivenAValueOnOneArmOnlyIsReadWithoutOne()
    {
        var result = Temporary("result");
        var stores = new Store(null, new LocalPlace(null, result), new Constant(null, 1, f.Int32));
        var body = Steps(new Declare(null, result, null), When(stores), new Return(null, new LocalValue(null, result)));

        Breaks(BodyRule.DefinedBeforeUse, "result is read on a path that gives it no value", Findings(body));
    }

    [Fact]
    public void ALocalGivenAValueOnBothArmsIsDefined()
    {
        var result = Temporary("result");
        var place = new LocalPlace(null, result);
        var arms = new Branch(null, new LocalValue(null, chosen), Steps(new Store(null, place, new Constant(null, 1, f.Int32))),
            Steps(new Store(null, place, new Constant(null, 2, f.Int32))));
        var body = Steps(new Declare(null, result, null), arms, new Return(null, new LocalValue(null, result)));

        Assert.Empty(Findings(body));
    }

    [Fact]
    public void AReadGuardedByTheTestThatGuardedTheStoreIsDefined()
    {
        var bound = Temporary("bound");
        var test = Temporary("test", truth: true);
        var tested = new Declare(null, test, new Test(null, TestKind.IsPresent, new LocalValue(null, chosen), null, f.Boolean));
        var stores = new Branch(null, new LocalValue(null, test), Steps(new Store(null, new LocalPlace(null, bound), new Constant(null, 1, f.Int32))), null);
        var reads = new Branch(null, new LocalValue(null, test), Steps(new Return(null, new LocalValue(null, bound))), null);

        Assert.Empty(Findings(Steps(new Declare(null, bound, null), tested, stores, reads)));
    }

    [Fact]
    public void ALocalReadAfterTheBlockThatDeclaresItIsUndeclared()
    {
        var inner = Temporary("inner");
        var declares = new Declare(null, inner, new Copy(null, new Constant(null, 1, f.Int32)));
        var body = Steps(Steps(declares), new Return(null, new LocalValue(null, inner)));

        Breaks(BodyRule.DefinedBeforeUse, "inner is read before it is declared", Findings(body));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnOperationReadsAFieldOnlyThroughAReadStep(bool settled)
    {
        var field = new Field("x", f.Int32, OwnershipKind.Unrestricted, default) { DeclaringType = f.Box };
        var method = new Method("Next", f.Int32, [], default) { DeclaringType = f.Box, Body = Block() };
        var self = new LoweredLocal("this", f.Box, LoweredLocalKind.Self, f.Box);
        var place = new MemberPlace(null, new LocalValue(null, self), field, f.Int32);
        var read = new Declare(null, Temporary("read"), new Read(null, place));
        Operand left = settled ? new LocalValue(null, read.Local) : place;
        var sum = new Declare(null, Temporary("sum"), new BinaryOperation(null, BinaryOperatorKind.Add, left, new Constant(null, 1, f.Int32), f.Int32));
        var body = Steps(read, sum, new Return(null, new LocalValue(null, sum.Local)));
        var request = Request(method: method);

        var findings = BodyCheck.Findings(request, new LoweredBody(request.Body, [], self, body, new BodyReferences([], [], [])));

        if(settled)
        {
            Assert.Empty(findings);
        }
        else
        {
            Breaks(BodyRule.SettledOperands, "Declare of sum takes a MemberPlace as a value", findings);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ALocalTypedByATypeParameterIsOpen(bool closed)
    {
        var local = new LoweredLocal("kept", closed ? f.Token : f.Open(), LoweredLocalKind.Temporary, null);
        var findings = Findings(Steps(new Declare(null, local, null)));

        if(closed)
        {
            Assert.Empty(findings);
        }
        else
        {
            Breaks(BodyRule.NoOpenType, "Declare of kept mentions the open type T", findings);
        }
    }

    [Fact]
    public void ABreakOutsideEveryLoopIsRejected()
    {
        Breaks(BodyRule.StructuredExits, "Break sits outside every Loop", Findings(Steps(When(new Break(null)))));
    }

    [Fact]
    public void AStepAfterAReturnInItsBlockIsRejected()
    {
        var body = Steps(new Return(null, null), new Evaluate(null, new Call(null, MethodKey.Plain(f.Risky), null, [], f.Int32)));

        Breaks(BodyRule.StructuredExits, "Evaluate follows Return in its block", Findings(body));
    }

    [Fact]
    public void ABreakInsideALoopAndAReturnLastInItsBlockAreStructured()
    {
        var loop = new Loop(null, Steps(When(new Break(null)), new Evaluate(null, new Call(null, MethodKey.Plain(f.Risky), null, [], f.Int32))));

        Assert.Empty(Findings(Steps(loop, new Return(null, null))));
    }

    [Fact]
    public void TheFailureNamesTheBodyAndEveryRuleItBreaks()
    {
        var request = Request(Owing());
        var steps = Steps(Made(), Risked(), Ends(), new Return(null, new LocalValue(null, Temporary("missing"))));
        var body = new LoweredBody(request.Body, [chosen], null, steps, new BodyReferences([], [], []));

        var failure = Assert.Throws<BodyCheckException>(() => BodyCheck.Require(request, body));

        Assert.Equal("Probe.Sink.Probe(Boolean)", failure.Body);
        Assert.StartsWith("Lowered body Probe.Sink.Probe(Boolean) breaks rule ", failure.Message);
        Assert.Contains("rule 3 (released exactly once): a is not released when a step throws", failure.Message);
        Assert.Contains("rule 1 (defined before use): missing is read before it is declared", failure.Message);
    }
}