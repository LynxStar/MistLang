using Mist.Backends.CSharpTranspiler.Staged.Check;
using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.Backends.CSharpTranspiler.Staged.Requests;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Backend.Staged.Check;

[Trait("Tier", "1")]
public sealed class BodyCheckStepKindTests
{
    private readonly LifetimeFragments f = new();

    private readonly LocalDeclarationStatement held;

    private readonly LoweredLocal a;

    private readonly LoweredLocal pending;

    public BodyCheckStepKindTests()
    {
        held = LifetimeFragments.Declare(f.Local("a"), f.New(1));
        a = new LoweredLocal("a", f.Token, LoweredLocalKind.Declared, held.Local);
        pending = new LoweredLocal("pending", f.Model.Type("Task"), LoweredLocalKind.Parameter, new Parameter("pending", f.Model.Type("Task")));
    }

    private static LoweredBlock Steps(params LoweredStatement[] steps)
    {
        var block = new LoweredBlock(null);
        block.Statements.AddRange(steps);
        return block;
    }

    private BodyRequest Request(LifetimePlan? plan = null, Method? method = null, TemporaryOwners? temporaries = null, MemberTable? writer = null)
    {
        method ??= f.Function("Probe", Block());
        return new BodyRequest(method, method.Body!, TypeSubstitution.Empty, plan ?? LifetimePlan.Empty, new([]), f.Boolean, f.Int32, new(),
            Temporaries: temporaries, Writer: writer);
    }

    private IReadOnlyList<BodyFinding> Findings(LoweredBlock block, BodyRequest? request = null, LoweredLocal? self = null)
    {
        request ??= Request();
        return BodyCheck.Findings(request, new LoweredBody(request.Body, [pending], self, block, new BodyReferences([], [], [], false)));
    }

    private static LifetimePlan Owing(params LocalDeclarationStatement[] declarations)
    {
        var plan = new LifetimePlan(declarations.ToDictionary(declaration => declaration.Local));
        foreach(var declaration in declarations)
        {
            plan.Owe(declaration.Local);
        }

        return plan;
    }

    private LoweredLocal Temporary(string name, IMistType? type = null)
    {
        return new LoweredLocal(name, type ?? f.Int32, LoweredLocalKind.Temporary, null);
    }

    private Declare Made()
    {
        var one = new LoweredArgument(new Constant(null, 1, f.Int32), ArgumentPassing.Value, null);
        return new Declare(held, a, new Construct(held.Initializer, f.Token, f.Token.ConstructorsList[0], [one]));
    }

    private Call Risky()
    {
        return new Call(null, MethodKey.Plain(f.Risky), null, [], f.Int32);
    }

    private Suspend Wait(Operand? work = null, LoweredLocal? result = null)
    {
        return new Suspend(null, new Copy(null, work ?? new LocalValue(null, pending)), result);
    }

    private MakeFunction Function(IReadOnlyList<LoweredLocal> captures, params LoweredStatement[] steps)
    {
        var type = f.Model.Interner.GetOrCreateFunctionType([], f.Void);
        return new MakeFunction("function", new LoweredFunction("function", [], Steps(steps), f.Void, captures), type);
    }

    private static void Breaks(BodyRule rule, string detail, IReadOnlyList<BodyFinding> findings)
    {
        var finding = Assert.Single(findings);
        Assert.Equal(rule, finding.Rule);
        Assert.Contains(detail, finding.Detail);
    }

    [Theory]
    [InlineData("tested")]
    [InlineData("tested through a copy")]
    [InlineData("untested")]
    public void WhatAnOptionalHoldsIsAPlaceOnlyUnderTheTestOfThatOptional(string proof)
    {
        var slot = Temporary("slot", f.Model.Interner.GetOrCreateUnionType([f.Int32, f.Void]));
        var seen = Temporary("seen", slot.Type);
        var present = Temporary("present", f.Boolean);
        var read = new Declare(null, Temporary("read"), new Read(null, new PayloadPlace(null, new LocalPlace(null, slot), f.Int32)));
        var subject = proof == "tested through a copy" ? seen : slot;
        var test = new Declare(null, present, new Test(null, TestKind.IsPresent, new LocalValue(null, subject), null, f.Boolean));
        var body = Steps(new Declare(null, slot, new StorageDefault("slot", slot.Type)), new Declare(null, seen, new Read(null, new LocalPlace(null, slot))), test,
            proof == "untested" ? read : new Branch(null, new LocalValue(null, present), Steps(read), null));

        if(proof == "untested")
        {
            Breaks(BodyRule.DefinedBeforeUse, "on a path where no test proved it is there", Findings(body));
        }
        else
        {
            Assert.Empty(Findings(body));
        }
    }

    [Fact]
    public void AFunctionIsCheckedAsABodyOfItsOwn()
    {
        var total = Temporary("total");
        var counted = new Declare(null, total, new Copy(null, new Constant(null, 0, f.Int32)));
        var adds = new Store(null, new LocalPlace(null, total), new Constant(null, 1, f.Int32));
        var reads = new Return(null, new LocalValue(null, Temporary("missing")));

        Assert.Empty(Findings(Steps(counted, new Declare(null, Temporary("made", f.Void), Function([total], adds)))));
        Breaks(BodyRule.DefinedBeforeUse, "missing is read before it is declared",
            Findings(Steps(new Declare(null, Temporary("made", f.Void), Function([], reads)))));
        Breaks(BodyRule.DefinedBeforeUse, "total is captured before it is declared",
            Findings(Steps(new Declare(null, Temporary("made", f.Void), Function([total], adds)), counted)));
    }

    [Fact]
    public void ACaughtCallRequiresItsFunctionAndArgumentsToBeDefined()
    {
        var function = Temporary("operation", new FunctionType([f.Int32], f.Int32));
        var input = Temporary("input");
        var call = new Attempt("catch", new LocalValue(null, function), [new LocalValue(null, input)], f.Box);
        var findings = Findings(Steps(new Declare(null, Temporary("result", f.Box), call)));

        Assert.Contains(findings, item => item.Rule == BodyRule.DefinedBeforeUse && item.Detail.Contains("operation is read", StringComparison.Ordinal));
        Assert.Contains(findings, item => item.Rule == BodyRule.DefinedBeforeUse && item.Detail.Contains("input is read", StringComparison.Ordinal));
    }

    [Fact]
    public void AWaitReadsItsWorkAndDefinesItsResult()
    {
        var result = Temporary("result");
        var absent = Temporary("absent", pending.Type);

        Assert.Empty(Findings(Steps(Wait(result: result), new Return(null, new LocalValue(null, result)))));
        Breaks(BodyRule.DefinedBeforeUse, "absent is read before it is declared", Findings(Steps(Wait(new LocalValue(null, absent)))));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AChosenPlaceNamesEveryCandidateFromLocalsThatExist(bool declared)
    {
        var (left, right, choice) = (Temporary("left"), Temporary("right"), Temporary("choice"));
        var chosen = new ChosenPlace(null, new LocalValue(null, choice), [new LocalPlace(null, left), new LocalPlace(null, right)], f.Int32);
        var zero = new Copy(null, new Constant(null, 0, f.Int32));
        var body = Steps(new Declare(null, choice, zero), new Declare(null, left, zero));
        if(declared)
        {
            body.Statements.Add(new Declare(null, right, zero));
        }

        body.Statements.Add(new Store(null, chosen, new Constant(null, 1, f.Int32)));

        if(declared)
        {
            Assert.Empty(Findings(body));
        }
        else
        {
            Breaks(BodyRule.DefinedBeforeUse, "right is read before it is declared", Findings(body));
        }
    }

    [Theory]
    [InlineData("stored receiver", true)]
    [InlineData("receiver by reference", true)]
    [InlineData("value parameter by reference", true)]
    [InlineData("stored storage of a struct", false)]
    public void ALocalWhoseReadsAreTakenAsFixedIsNeverWritten(string write, bool broken)
    {
        var storage = write == "stored storage of a struct";
        var self = new LoweredLocal("this", storage ? HandBuiltModel.Struct("Tally") : f.Box, LoweredLocalKind.Self, null)
        {
            Passing = storage ? ArgumentPassing.Reference : ArgumentPassing.Value,
        };
        var length = new LoweredLocal("N", f.Int32, LoweredLocalKind.ValueParameter, null);
        LoweredStatement call(LoweredLocal target)
        {
            var written = new LoweredArgument(new LocalPlace(null, target), ArgumentPassing.Reference, null);
            return new Evaluate(null, new Call(null, MethodKey.Plain(f.Risky), null, [written], f.Int32));
        }

        var step = write switch
        {
            "receiver by reference" => call(self),
            "value parameter by reference" => call(length),
            _ => new Store(null, new LocalPlace(null, self), new LocalValue(null, self)),
        };
        var request = Request();

        var findings = BodyCheck.Findings(request, new LoweredBody(request.Body, [length, pending], self, Steps(step), new BodyReferences([], [], [], false)));

        if(broken)
        {
            Breaks(BodyRule.SettledOperands, $"can store to {(write.StartsWith("value", StringComparison.Ordinal) ? "N" : "this")}, whose reads are taken as fixed", findings);
        }
        else
        {
            Assert.Empty(findings);
        }
    }

    [Theory]
    [InlineData("wait")]
    [InlineData("choice")]
    [InlineData("function value")]
    public void TheNewOperandPositionsTakeSettledOperands(string position)
    {
        var field = new Field("x", f.Int32, OwnershipKind.Unrestricted, default) { DeclaringType = f.Box };
        var box = new LoweredLocal("box", f.Box, LoweredLocalKind.Parameter, new Parameter("box", f.Box));
        var unread = new MemberPlace(null, new LocalValue(null, box), field, f.Int32);
        LoweredStatement step = position switch
        {
            "wait" => Wait(unread),
            "choice" => new Store(null, new ChosenPlace(null, unread, [new LocalPlace(null, box), new LocalPlace(null, box)], f.Box), new LocalValue(null, box)),
            _ => new Evaluate(null, new Invoke("call", unread, [], f.Void)),
        };
        var request = Request();

        var findings = BodyCheck.Findings(request, new LoweredBody(request.Body, [box, pending], null, Steps(step), new BodyReferences([], [], [], false)));

        Breaks(BodyRule.SettledOperands, "takes a MemberPlace as a value", findings);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AValueYieldedByAnEndingIsEndedInTurn(bool ended)
    {
        var yielded = Temporary("yielded", f.Token);
        var ending = Steps(new Declare(held, yielded, new Call(held, MethodKey.Plain(f.Make), null, [], f.Token)));
        if(ended)
        {
            ending.Statements.Add(new Release(held, new LocalPlace(held, yielded), Steps(new Evaluate(held, Risky()))));
        }

        var body = Steps(Made(), new OnExit(held, Steps(), Steps(new Release(held, new LocalPlace(held, a), ending))));
        var findings = Findings(body, Request(Owing(held)));

        if(ended)
        {
            Assert.Empty(findings);
        }
        else
        {
            Breaks(BodyRule.ReleasedExactlyOnce, "yielded is never released", findings);
        }
    }

    [Fact]
    public void AStepThatCanThrowBetweenAYieldAndItsEndingSkipsThatEnding()
    {
        var yielded = Temporary("yielded", f.Token);
        var ending = Steps(new Declare(held, yielded, new Call(held, MethodKey.Plain(f.Make), null, [], f.Token)),
            new Evaluate(held, Risky()), new Release(held, new LocalPlace(held, yielded)));
        var body = Steps(Made(), new OnExit(held, Steps(), Steps(new Release(held, new LocalPlace(held, a), ending))));

        Breaks(BodyRule.ReleasedExactlyOnce, "yielded is not released when a step throws", Findings(body, Request(Owing(held))));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheReleaseChainMemberEndsWhatItsReceiverYields(bool ended)
    {
        var chain = MemberBody.Routine(f.Token, f.Void);
        var self = new LoweredLocal("this", f.Token, LoweredLocalKind.Self, f.Token);
        var yielded = Temporary("yielded", f.Token);
        var body = Steps(new Declare(chain.Declaration, yielded, new Call(chain.Declaration, MethodKey.Plain(f.Make), null, [], f.Token)));
        if(ended)
        {
            var again = new Call(chain.Declaration, chain, new LocalPlace(chain.Declaration, yielded), [], f.Void);
            body.Statements.Add(new Release(chain.Declaration, new LocalPlace(chain.Declaration, yielded), Steps(new Evaluate(chain.Declaration, again))));
        }

        var findings = Findings(body, Request(method: chain.Declaration), self);

        if(ended)
        {
            Assert.Empty(findings);
        }
        else
        {
            Breaks(BodyRule.ReleasedExactlyOnce, "yielded is never released", findings);
        }
    }

    [Fact]
    public void AWaitCanThrowSoAValueHeldAcrossItNeedsCleanup()
    {
        var ends = new Release(held, new LocalPlace(held, a));

        Breaks(BodyRule.ReleasedExactlyOnce, "a is not released when a step throws", Findings(Steps(Made(), Wait(), ends), Request(Owing(held))));
        Assert.Empty(Findings(Steps(Made(), new OnExit(held, Steps(Wait()), Steps(ends))), Request(Owing(held))));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AReleaseThrowsOnlyWhereItsStepsCan(bool throws)
    {
        var second = LifetimeFragments.Declare(f.Local("b"), f.New(2));
        var b = new LoweredLocal("b", f.Token, LoweredLocalKind.Declared, second.Local);
        var first = new Release(second, new LocalPlace(second, b), throws ? Steps(new Evaluate(second, Risky())) : null);
        var body = Steps(Made(), new Declare(second, b, new Copy(second, new LocalValue(second, a))), first, new Release(held, new LocalPlace(held, a)));
        var findings = Findings(body, Request(Owing(held, second)));

        if(throws)
        {
            Breaks(BodyRule.ReleasedExactlyOnce, "a is not released when a step throws", findings);
        }
        else
        {
            Assert.Empty(findings);
        }
    }

    [Theory]
    [InlineData("held first")]
    [InlineData("held after")]
    [InlineData("flagged after")]
    public void ALocalFilledBesideALentTemporaryIsOwnedFromTheStoreThatFillsIt(string order)
    {
        var lent = f.New(2);
        var from = new Method("From", f.Token, [new Parameter("t", f.Token)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var filled = LifetimeFragments.Declare(f.Local("made"), f.Call(from, lent));
        var made = new LoweredLocal("made", f.Token, LoweredLocalKind.Declared, filled.Local);
        var loan = new LoweredLocal("loan", f.Token, LoweredLocalKind.Temporary, lent);
        var ownsLoan = new LoweredLocal("ownsLoan", f.Boolean, LoweredLocalKind.OwnershipFlag, lent);
        var ownsMade = new LoweredLocal("ownsMade", f.Boolean, LoweredLocalKind.OwnershipFlag, filled.Local);
        var owners = new TemporaryOwners(_ => [], root => root == filled.Initializer ? [lent] : [], _ => [], _ => []);
        var one = new LoweredArgument(new Constant(null, 2, f.Int32), ArgumentPassing.Value, null);
        var value = Temporary("value", f.Token);
        var fills = new List<LoweredStatement>
        {
            new Store(lent, new LocalPlace(lent, loan), new LocalValue(lent, Temporary("fresh", f.Token))),
            new Store(lent, new LocalPlace(lent, ownsLoan), new Constant(lent, true, f.Boolean)),
            new Declare(filled, value, new Call(filled, MethodKey.Plain(from), null, [new LoweredArgument(new LocalValue(lent, loan), ArgumentPassing.Value, null)], f.Token)),
            new Store(filled, new LocalPlace(filled, made), new LocalValue(filled, value)),
        };
        if(order != "flagged after")
        {
            fills.Add(new Store(filled, new LocalPlace(filled, ownsMade), new Constant(filled, true, f.Boolean)));
        }

        fills.Insert(0, new Declare(lent, ((LocalValue)((Store)fills[0]).Value).Local, new Construct(lent, f.Token, f.Token.ConstructorsList[0], [one])));
        var endsLoan = new Release(lent, new LocalPlace(lent, loan), Steps(new Evaluate(lent, Risky())));
        var lending = Steps(new Declare(lent, loan, null), new Declare(lent, ownsLoan, new Copy(lent, new Constant(lent, false, f.Boolean))),
            new OnExit(lent, Steps([.. fills]), Steps(new Branch(lent, new LocalValue(lent, ownsLoan), Steps(endsLoan), null))));
        var flag = new Declare(filled.Local, ownsMade, new Copy(filled.Local, new Constant(filled.Local, order == "flagged after", f.Boolean)));
        var endsMade = new Branch(filled, new LocalValue(filled, ownsMade), Steps(new Release(filled, new LocalPlace(filled, made))), null);
        var body = order switch
        {
            "held first" => Steps(new Declare(filled, made, null), flag, new OnExit(filled, Steps(lending), Steps(endsMade))),
            "held after" => Steps(new Declare(filled, made, null), flag, lending, new OnExit(filled, Steps(), Steps(endsMade))),
            _ => Steps(new Declare(filled, made, null), lending, flag, new OnExit(filled, Steps(), Steps(endsMade))),
        };

        var findings = Findings(body, Request(Owing(filled), f.Function("Fill", Block(filled)), owners));

        if(order == "held first")
        {
            Assert.Empty(findings);
        }
        else
        {
            Breaks(BodyRule.ReleasedExactlyOnce, "made is not released when a step throws", findings);
        }
    }

    [Theory]
    [InlineData("owner")]
    [InlineData("argument")]
    [InlineData("function")]
    public void AKeyAndAFunctionCarryOnlyClosedTypes(string position)
    {
        var open = f.Open();
        LoweredStatement step = position switch
        {
            "owner" => new Evaluate(null, new Call(null, new MethodKey(f.Risky, open, []), null, [], f.Int32)),
            "argument" => new Evaluate(null, new Call(null, new MethodKey(f.Risky, f.Sink, [open]), null, [], f.Int32)),
            _ => new Evaluate(null, new MakeFunction("function", new LoweredFunction("function", [], Steps(), open, []), f.Void)),
        };

        Breaks(BodyRule.NoOpenType, "mentions the open type T", Findings(Steps(step)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ACallOnTheReceiverNamesWhatTheWritersTableBinds(bool bound)
    {
        var root = Struct("Root");
        var contract = new AbstractType("IHold", "Probe", null, null, null);
        var slot = new Method("Label", f.Int32, [], default) { DeclaringType = contract };
        var answer = new Method("Label", f.Int32, [], default) { DeclaringType = root, Body = Block() };
        var go = new Method("Go", f.Int32, [], default) { DeclaringType = root, Body = Block() };
        var writer = new MemberTable(root, null, [], [], [contract], [new(MethodKey.Plain(slot), MethodKey.Plain(answer))]);
        var self = new LoweredLocal("this", root, LoweredLocalKind.Self, root);
        var target = new MethodKey(bound ? answer : slot, root, []);
        var body = Steps(new Evaluate(null, new Call(null, target, new LocalPlace(null, self), [], f.Int32)));

        var findings = Findings(body, Request(method: go, writer: writer), self);

        if(bound)
        {
            Assert.Empty(findings);
        }
        else
        {
            Breaks(BodyRule.NoOpenType, "names the slot Label on Root, which the member table binds elsewhere", findings);
        }
    }

    [Fact]
    public void AnEndingCannotLeaveByItselfAndAFunctionStartsItsOwnExits()
    {
        var leaves = new Release(held, new LocalPlace(held, a), Steps(new Return(null, null)));
        var returns = new Evaluate(null, Function([], new Return(null, null)));
        var breaks = new Loop(null, Steps(new Evaluate(null, Function([], new Break(null))), new Break(null)));

        Breaks(BodyRule.StructuredExits, "Return leaves a cleanup block", Findings(Steps(Made(), leaves), Request(Owing(held))));
        Assert.Empty(Findings(Steps(Made(), new OnExit(held, Steps(), Steps(new Release(held, new LocalPlace(held, a)), returns))), Request(Owing(held))));
        Breaks(BodyRule.StructuredExits, "Break sits outside every Loop", Findings(Steps(breaks)));
    }
}