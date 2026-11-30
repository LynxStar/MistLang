using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// Ownership-v3 Requirement 20 over hand-built bodies: a call of a member that reads an owned value from context lends the
/// installed value as an argument of the tier its reads need would, so each context form gets the verdict of its argument
/// twin.
/// </summary>
[Trait("Tier", "2")]
public sealed class ContextLeaseFlowTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly IMistType task;
    private readonly Method drop;
    private readonly Method peek;
    private readonly Method bump;
    private readonly Method peekArg;
    private readonly Method bumpArg;
    private readonly Method peekNow;
    private readonly Method keep;
    private readonly LocalVariable tk;
    private readonly Method bumpNow;
    private readonly Method peekArgNow;
    private readonly Method bumpArgNow;
    private readonly Method peekRig;
    private readonly Method bumpRig;

    public ContextLeaseFlowTests()
    {
        var definition = f.Model.Type("Task<>");
        definition.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant, IsIntrinsic = true };
        drop = new Method("Drop", f.Int32, [], new MemberModifiers { IsIntrinsic = true }) { DeclaringType = definition };
        definition.MethodsList.Add(drop);
        task = f.Model.Interner.GetOrCreateConstructedType(definition, [f.Int32]);
        peek = Reader("Peek", task, writes: false, isAsync: true);
        bump = Reader("Bump", task, writes: true, isAsync: true);
        peekNow = Reader("PeekNow", f.Int32, writes: false, isAsync: false);
        peekArg = Async("PeekArg", task, Tiered("t", f.Ticket, OwnershipKind.Frozen));
        bumpArg = Async("BumpArg", task, Tiered("t", f.Ticket, OwnershipKind.Borrowed));
        keep = Async("Keep", task, Tiered("k", task, OwnershipKind.Unrestricted));
        tk = Local("tk", f.Ticket);
        bumpNow = Reader("BumpNow", f.Int32, writes: true, isAsync: false);
        peekArgNow = Static("PeekArgNow", f.Int32, Tiered("t", f.Ticket, OwnershipKind.Frozen));
        bumpArgNow = Static("BumpArgNow", f.Int32, Tiered("t", f.Ticket, OwnershipKind.Borrowed));
        peekRig = RigReader("PeekRig", writes: false);
        bumpRig = RigReader("BumpRig", writes: true);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void ABorrowedLeaseOfTheInstalledValueRefusesAReaderWhileItIsLive(bool explicitly, bool pending)
    {
        var b = Local("b", f.Ticket, OwnershipKind.Borrowed);
        var a = Local("a", task);
        Statement read = pending ? Declare(a, explicitly ? Invoke(peekArg, 37, Ref(tk, 37)) : Invoke(peek, 37)) : Run(explicitly ? Invoke(peekArgNow, 37, Ref(tk, 37)) : Invoke(peekNow, 37));
        Statement[] awaited = pending ? [Run(Await(Ref(a)))] : [];

        var found = Installed([Declare(b, Ref(tk)), read, Run(Assign(Access(Ref(b), f.Id), HandBuiltModel.Literal(f.Int32, 3L))), .. awaited]);

        Assert.Equal(("MIST0229", 37), (Assert.Single(found).Number.Value, Assert.IsType<SourceRange>(found[0].Location).Offset));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFrozenLeaseOfTheInstalledValueAdmitsAReader(bool explicitly)
    {
        var frozen = Local("fz", f.Ticket, OwnershipKind.Frozen);

        Assert.Empty(Installed(Declare(frozen, Ref(tk)), Run(explicitly ? Invoke(peekArgNow, 37, Ref(tk)) : Invoke(peekNow, 37)), Run(Access(Ref(frozen), f.Id))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFrozenLeaseOfTheInstalledValueBesideAWriterGetsTheAnswerOfItsTwin(bool explicitly)
    {
        var frozen = Local("fz", f.Ticket, OwnershipKind.Frozen);

        AssertAt37("MIST0229", Installed(Declare(frozen, Ref(tk)), Run(explicitly ? Invoke(bumpArgNow, 37, Ref(tk, 37)) : Invoke(bumpNow, 37)), Run(Access(Ref(frozen), f.Id))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TwoReadersInARowAtDifferentTiersAreAdmitted(bool explicitly)
    {
        Assert.Empty(Installed(Run(explicitly ? Invoke(peekArgNow, 0, Ref(tk)) : Invoke(peekNow, 0)), Run(explicitly ? Invoke(bumpArgNow, 0, Ref(tk)) : Invoke(bumpNow, 0))));
    }

    [Theory]
    [InlineData("frozen", "a writer", "MIST0234")]
    [InlineData("frozen", "a reader", null)]
    [InlineData("borrowed", "a reader", "MIST0234")]
    [InlineData("borrowed", "nothing", null)]
    public void AFieldLeaseOfTheInstalledValueIsJudgedAgainstAReaderOfTheWhole(string lease, string reader, string? expected)
    {
        var rig = Local("rig", f.Rig);
        var engine = Local("e", f.Engine, lease == "frozen" ? OwnershipKind.Frozen : OwnershipKind.Borrowed);
        Statement[] read = reader switch
        {
            "a writer" => [Run(Invoke(bumpRig, 37))],
            "a reader" => [Run(Invoke(peekRig, 37))],
            _ => [],
        };
        var body = HandBuiltModel.Block(new WithBlockStatement(New(f.Rig), HandBuiltModel.Block([Declare(engine, Access(Ref(rig), f.First)), .. read, Run(Access(Ref(engine), f.Rpm))]), rig));

        var found = Analyze(new OwnershipAnalyzer(), body, member: null);

        Assert.Equal(expected is null ? [] : [(expected, 37)], found.Select(only => (only.Number.Value, Assert.IsType<SourceRange>(only.Location).Offset)));
    }

    [Theory]
    [InlineData("reads it")]
    [InlineData("reassigns it, then lends the new value borrowed around a reader")]
    public void AReaderUnderAWithThatTookAnOwnedLocalIsAdmitted(string use)
    {
        var t = Local("t", f.Ticket);
        var b = Local("b", f.Ticket, OwnershipKind.Borrowed);
        Statement[] inside = use == "reads it"
            ? [Run(Invoke(peekNow, 0)), Run(Invoke(bumpNow, 0))]
            : [Run(Assign(Ref(t), New(f.Ticket))), Declare(b, Ref(t)), Run(Invoke(peekNow, 0)), Run(Assign(Access(Ref(b), f.Id), HandBuiltModel.Literal(f.Int32, 6L)))];

        Assert.Empty(Analyze(new OwnershipAnalyzer(), HandBuiltModel.Block(Declare(t, New(f.Ticket)), new WithBlockStatement(Ref(t), HandBuiltModel.Block(inside))), member: null));
    }

    [Theory]
    [InlineData("a frozen reader", null)]
    [InlineData("a writing reader", "MIST0569")]
    public void AnInferredLeaseOfTheInstalledValueMeetsAReaderAsItsTwinWould(string reader, string? expected)
    {
        var x = Local("x", f.Ticket, infers: true);
        var body = HandBuiltModel.Block(new WithBlockStatement(New(f.Ticket),
            HandBuiltModel.Block(Declare(x, Ref(tk)), Run(Invoke(reader == "a frozen reader" ? peekNow : bumpNow, 37)), Run(Invoke(peekArgNow, 0, Ref(x)))), tk));

        Assert.Equal(expected is null ? [] : [expected], Analyze(new TierInferenceAnalyzer(), body, member: null).Select(only => only.Number.Value));
    }

    [Theory]
    [InlineData(true, "MIST0601")]
    [InlineData(false, null)]
    public void AnAsyncBlockWhoseReaderTaskSitsInABlockLocalHoldsTheLease(bool passedOn, string? expected)
    {
        var u = Local("u", task);
        var held = Local("held", task);
        var block = new AsyncBlockExpression(HandBuiltModel.Node(37), HandBuiltModel.Block(Declare(u, Invoke(peek, 0)), Run(Await(Ref(u)))), task, isValueTask: false);
        Statement[] uses = passedOn ? [Run(Invoke(keep, 0, block))] : [Declare(held, block), Run(Await(Ref(held))), Run(Assign(Access(Ref(tk), f.Id), HandBuiltModel.Literal(f.Int32, 9L)))];

        Assert.Equal(expected is null ? [] : [expected], Installed(uses).Select(only => only.Number.Value));
    }

    [Theory]
    [InlineData(false, "MIST0229")]
    [InlineData(true, null)]
    public void AnAsyncBlockWhoseReaderTaskSitsInABlockLocalLendsItUntilAwaited(bool awaitedFirst, string? expected)
    {
        var u = Local("u", task);
        var held = Local("held", task);
        var block = new AsyncBlockExpression(HandBuiltModel.Node(), HandBuiltModel.Block(Declare(u, Invoke(peek, 0)), Run(Await(Ref(u)))), task, isValueTask: false);
        var write = Run(Assign(Access(Ref(tk, 37), f.Id, 37), HandBuiltModel.Literal(f.Int32, 9L)));
        Statement[] uses = awaitedFirst ? [Declare(held, block), Run(Await(Ref(held))), write] : [Declare(held, block), write, Run(Await(Ref(held)))];

        Assert.Equal(expected is null ? [] : [expected], Installed(uses).Select(only => only.Number.Value));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AReaderThenAWriterPendingTogetherIsRefusedAtTheWriter(bool explicitly)
    {
        var a = Local("a", task);
        var c = Local("c", task);

        AssertAt37("MIST0229", Installed(Declare(a, Read(explicitly)), Declare(c, Write(explicitly, 37)), Run(Await(Ref(a))), Run(Await(Ref(c)))), reports: 2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TwoReadersPendingTogetherAreAdmitted(bool explicitly)
    {
        var a = Local("a", task);
        var b = Local("b", task);

        Assert.Empty(Installed(Declare(a, Read(explicitly)), Declare(b, Read(explicitly)), Run(Await(Ref(a))), Run(Await(Ref(b)))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TwoWritersPendingTogetherAreRefusedAtTheSecond(bool explicitly)
    {
        var a = Local("a", task);
        var c = Local("c", task);

        AssertAt37("MIST0229", Installed(Declare(a, Write(explicitly)), Declare(c, Write(explicitly, 37)), Run(Await(Ref(a))), Run(Await(Ref(c)))), 2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheInstallerCannotChangeTheValueWhileAReaderIsPending(bool explicitly)
    {
        var a = Local("a", task);

        AssertAt37("MIST0229", Installed(Declare(a, Read(explicitly)), Run(Assign(Access(Ref(tk, 37), f.Id, 37), HandBuiltModel.Literal(f.Int32, 9L))), Run(Await(Ref(a)))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AWriterAfterTheReaderIsAwaitedIsAdmitted(bool explicitly)
    {
        var a = Local("a", task);
        var c = Local("c", task);

        Assert.Empty(Installed(Declare(a, Read(explicitly)), Run(Await(Ref(a))), Declare(c, Write(explicitly)), Run(Await(Ref(c)))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnAsyncBlockThatReadsTheInstalledValueHoldsItsLeaseSoItsTaskCannotLeaveTheWith(bool explicitly)
    {
        var read = explicitly ? Invoke(Static("PeekArgNow", f.Int32, Tiered("t", f.Ticket, OwnershipKind.Frozen)), 0, Ref(tk)) : Invoke(peekNow, 0);
        var block = new AsyncBlockExpression(HandBuiltModel.Node(37), HandBuiltModel.Block(Run(read)), task, isValueTask: false);

        AssertAt37("MIST0601", Installed(Run(Invoke(keep, 0, block))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATaskStartedInAMemberThatHoldsTheLeaseCannotLeaveIt(bool explicitly)
    {
        var parameter = Tiered("t", f.Ticket, OwnershipKind.Frozen);
        var produced = explicitly ? Invoke(peekArg, 37, Ref(Bound(parameter))) : Invoke(peek, 37);
        var body = HandBuiltModel.Block(Run(Invoke(keep, 0, produced)));
        var later = new Method("Later", f.Void, explicitly ? [parameter] : [], new MemberModifiers { IsStatic = true, IsAsync = true }) { Body = body };

        AssertAt37("MIST0601", Analyze(new OwnershipAnalyzer(), body, later));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALambdaThatReadsTheInstalledValueCapturesItsLease(bool explicitly)
    {
        var read = explicitly ? Invoke(Static("PeekArgNow", f.Int32, Tiered("t", f.Ticket, OwnershipKind.Frozen)), 0, Ref(tk)) : Invoke(peekNow, 0);
        var lambda = new LambdaExpression(HandBuiltModel.Node(explicitly ? 0 : 37), [], read, null, false, new FunctionType([], f.Int32));
        var found = Analyze(new EscapeAnalyzer(), HandBuiltModel.Block(new WithBlockStatement(New(f.Ticket), HandBuiltModel.Block(Run(lambda)), tk)), member: null);

        Assert.Equal("MIST0269", Assert.Single(found).Number.Value);
    }

    [Theory]
    [InlineData(false, "MIST0229")]
    [InlineData(true, null)]
    public void ALiftWhoseCallRunsAReaderInsideItsTaskLendsTheValueUntilAwaited(bool awaitedFirst, string? expected)
    {
        var t = Local("t", task);
        var two = Static("Two", f.Int32, new Parameter("a", f.Int32), new Parameter("b", f.Int32));
        var nap = Static("Nap", f.Int32);
        var lift = new AsyncExpression(HandBuiltModel.Node(), Invoke(two, 0, Invoke(nap, 0), Invoke(peekNow, 0)), task, isLift: true);
        var write = Run(Assign(Access(Ref(tk, 37), f.Id, 37), HandBuiltModel.Literal(f.Int32, 9L)));
        Statement[] uses = awaitedFirst ? [Declare(t, lift), Run(Await(Ref(t))), write] : [Declare(t, lift), write, Run(Await(Ref(t)))];

        Assert.Equal(expected is null ? [] : [expected], Installed(uses).Select(only => only.Number.Value));
    }

    [Theory]
    [InlineData(true, ThisTier.Borrowed)]
    [InlineData(false, ThisTier.Frozen)]
    public void AReaderWhoseClauseBindingIsClonedReadsItAtTheTierTheCloneNeeds(bool cloneWritesThis, ThisTier expected)
    {
        var self = new ThisExpression(HandBuiltModel.Node(), f.Engine);
        var cloneBody = cloneWritesThis ? HandBuiltModel.Block(Run(Assign(Access(self, f.Rpm), HandBuiltModel.Literal(f.Int32, 1L)))) : HandBuiltModel.Block(Run(Access(self, f.Rpm)));
        f.Engine.MethodsList.Add(new Method("Clone", f.Engine, [], DeclarationFragments.Public with { IsOwned = true }) { DeclaringType = f.Engine, Body = cloneBody });
        var bound = new LocalVariable("c", f.Engine) { IsContextBound = true, IsClauseBound = true };
        var keepIt = Static("KeepIt", f.Void, Tiered("e", f.Engine, OwnershipKind.Owned));
        var take = new Method("Take", f.Void, [], new MemberModifiers { IsStatic = true, Accessibility = Accessibility.Public })
        {
            Body = HandBuiltModel.Block(Run(Invoke(keepIt, 0, new CloneExpression(HandBuiltModel.Node(), Ref(bound))))),
        };
        take.ContextBindingsList.Add(new ContextBinding(f.Engine, "c"));

        Assert.Equal(expected, Assert.Single(ContextReads.Empty.ReadsOf(take)).Tier);
    }

    [Theory]
    [InlineData("reads it after the reader", "MIST0229")]
    [InlineData("writes it before the reader only", null)]
    public void ABorrowedLeaseOfTheInstalledValueMeetsAReaderOnlyWhileItIsUsedAfterIt(string use, string? expected)
    {
        var b = Local("b", f.Ticket, OwnershipKind.Borrowed);
        var write = Run(Assign(Access(Ref(b), f.Id), HandBuiltModel.Literal(f.Int32, 3L)));
        Statement[] body = use == "reads it after the reader" ? [Declare(b, Ref(tk)), Run(Invoke(peekNow, 37)), write] : [Declare(b, Ref(tk)), write, Run(Invoke(peekNow, 37))];

        Assert.Equal(expected is null ? [] : [expected], Installed(body).Select(only => only.Number.Value));
    }

    [Theory]
    [InlineData("uses it frozen after a writing reader", "MIST0229 MIST0569")]
    [InlineData("uses it frozen before a writing reader only", null)]
    [InlineData("writes through it before a frozen reader only", null)]
    public void AnInferredLeaseOfTheInstalledValueMeetsAReaderOnlyWhereItIsUsedAfterIt(string use, string? expected)
    {
        var conn = new LocalVariable("conn", f.Ticket) { IsContextBound = true };
        var x = Local("x", f.Ticket, infers: true);
        Statement[] inside = use switch
        {
            "uses it frozen after a writing reader" => [Declare(x, Ref(conn)), Run(Invoke(peekArgNow, 0, Ref(x))), Run(Invoke(bumpNow, 37)), Run(Invoke(peekArgNow, 0, Ref(x)))],
            "uses it frozen before a writing reader only" => [Declare(x, Ref(conn)), Run(Invoke(peekArgNow, 0, Ref(x))), Run(Invoke(bumpNow, 37))],
            _ => [Declare(x, Ref(conn)), Run(Assign(Access(Ref(x), f.Id), HandBuiltModel.Literal(f.Int32, 5L))), Run(Invoke(peekNow, 37))],
        };
        var body = HandBuiltModel.Block(new WithBlockStatement(New(f.Ticket), HandBuiltModel.Block(inside), conn));

        Assert.Equal(expected?.Split(' ') ?? [], Diagnose(body).Select(only => only.Number.Value));
    }

    [Theory]
    [InlineData("uses it frozen after a writing reader", "MIST0229")]
    [InlineData("uses it frozen before a writing reader only", null)]
    [InlineData("writes through it around a frozen reader", "MIST0229 MIST0569")]
    [InlineData("writes through it before a frozen reader only", null)]
    public void APatternLeaseOfTheWithBindingMeetsAReaderOnlyWhereItIsUsedAfterIt(string use, string? expected)
    {
        var t = Local("t", f.Ticket, infers: true);
        var test = new IsPatternExpression(HandBuiltModel.Node(), Ref(tk), new TypeTestPattern(HandBuiltModel.Node(), f.Ticket, t), f.Model.Type("Boolean"));
        Statement write(long value)
        {
            return Run(Assign(Access(Ref(t), f.Id), HandBuiltModel.Literal(f.Int32, value)));
        }

        Statement[] inside = use switch
        {
            "uses it frozen after a writing reader" => [Run(Invoke(peekArgNow, 0, Ref(t))), Run(Invoke(bumpNow, 37)), Run(Invoke(peekArgNow, 0, Ref(t)))],
            "uses it frozen before a writing reader only" => [Run(Invoke(peekArgNow, 0, Ref(t))), Run(Invoke(bumpNow, 37))],
            "writes through it around a frozen reader" => [write(1), Run(Invoke(peekNow, 37)), write(2)],
            _ => [write(1), Run(Invoke(peekNow, 37))],
        };
        var body = HandBuiltModel.Block(new WithBlockStatement(New(f.Ticket), HandBuiltModel.Block(new IfStatement(test, HandBuiltModel.Block(inside), null)), tk));

        Assert.Equal(expected?.Split(' ') ?? [], Diagnose(body).Select(only => only.Number.Value).Distinct().Order());
    }

    [Theory]
    [InlineData("a declared frozen lease used after the writer", "MIST0234")]
    [InlineData("a declared frozen lease used before the writer only", null)]
    [InlineData("an alias of a frozen lease used after the writer", "MIST0234")]
    [InlineData("an inferred lease used after the writer", "MIST0234 MIST0569")]
    [InlineData("an inferred lease used before the writer only", null)]
    public void AFieldLeaseOfTheInstalledValueMeetsAWriterOfTheWholeOnlyWhileItIsUsedAfterIt(string lease, string? expected)
    {
        var inferred = lease.StartsWith("an inferred", StringComparison.Ordinal);
        var rig = Local("rig", f.Rig);
        var engine = Local("e", f.Engine, inferred ? OwnershipKind.Unrestricted : OwnershipKind.Frozen, infers: inferred);
        var alias = Local("a", f.Engine, OwnershipKind.Frozen);
        var lookEngine = Static("LookEngine", f.Int32, Tiered("e", f.Engine, OwnershipKind.Frozen));
        var look = Run(Invoke(lookEngine, 0, Ref(engine)));
        var writer = Run(Invoke(bumpRig, 37));
        Statement[] inside = lease switch
        {
            "an alias of a frozen lease used after the writer" => [Declare(engine, Access(Ref(rig), f.First)), Declare(alias, Ref(engine)), writer, Run(Invoke(lookEngine, 0, Ref(alias)))],
            _ when lease.EndsWith("used after the writer", StringComparison.Ordinal) => [Declare(engine, Access(Ref(rig), f.First)), writer, look],
            _ => [Declare(engine, Access(Ref(rig), f.First)), look, writer],
        };
        var body = HandBuiltModel.Block(new WithBlockStatement(New(f.Rig), HandBuiltModel.Block(inside), rig));

        Assert.Equal(expected?.Split(' ') ?? [], Diagnose(body).Select(only => only.Number.Value).Distinct().Order());
    }

    [Theory]
    [InlineData("an inner block passed on", "MIST0601")]
    [InlineData("an inner block awaited before the installer writes", null)]
    [InlineData("an inner block pending while the installer writes", "MIST0229")]
    [InlineData("a lift whose task runs the reader passed on", "MIST0601")]
    [InlineData("a lift whose task runs the reader awaited before the installer writes", null)]
    public void AnAsyncBlockHoldsTheLeaseOfEveryReadInTheBlocksAndLiftsItRuns(string shape, string? expected)
    {
        var u = Local("u", task);
        var v = Local("v", task);
        var held = Local("held", task);
        var two = Static("Two", f.Int32, new Parameter("a", f.Int32), new Parameter("b", f.Int32));
        var nap = Static("Nap", f.Int32);
        Expression inner = shape.StartsWith("a lift", StringComparison.Ordinal)
            ? new AsyncExpression(HandBuiltModel.Node(), Invoke(two, 0, Invoke(nap, 0), Invoke(peekNow, 0)), task, isLift: true)
            : new AsyncBlockExpression(HandBuiltModel.Node(), HandBuiltModel.Block(Declare(u, Invoke(peek, 0)), Run(Await(Ref(u)))), task, isValueTask: false);
        var block = new AsyncBlockExpression(HandBuiltModel.Node(37), HandBuiltModel.Block(Declare(v, inner), Run(Await(Ref(v)))), task, isValueTask: false);
        var write = Run(Assign(Access(Ref(tk, 37), f.Id, 37), HandBuiltModel.Literal(f.Int32, 9L)));
        Statement[] uses = shape switch
        {
            _ when shape.EndsWith("passed on", StringComparison.Ordinal) => [Run(Invoke(keep, 0, block))],
            _ when shape.EndsWith("pending while the installer writes", StringComparison.Ordinal) => [Declare(held, block), write, Run(Await(Ref(held)))],
            _ => [Declare(held, block), Run(Await(Ref(held))), write],
        };

        Assert.Equal(expected is null ? [] : [expected], Installed(uses).Select(only => only.Number.Value).Distinct());
    }

    [Theory]
    [InlineData(true, "MIST0229")]
    [InlineData(false, null)]
    public void AReaderWhoseClauseBindingIsClonedMeetsAPendingFrozenReaderAtTheTierTheCloneNeeds(bool cloneWritesThis, string? expected)
    {
        var self = new ThisExpression(HandBuiltModel.Node(), f.Engine);
        var cloneBody = cloneWritesThis ? HandBuiltModel.Block(Run(Assign(Access(self, f.Rpm), HandBuiltModel.Literal(f.Int32, 1L)))) : HandBuiltModel.Block(Run(Access(self, f.Rpm)));
        f.Engine.MethodsList.Add(new Method("Clone", f.Engine, [], DeclarationFragments.Public with { IsOwned = true }) { DeclaringType = f.Engine, Body = cloneBody });
        var bound = new LocalVariable("c", f.Engine) { IsContextBound = true, IsClauseBound = true };
        var keepIt = Static("KeepIt", f.Void, Tiered("e", f.Engine, OwnershipKind.Owned));
        var take = new Method("Take", f.Void, [], new MemberModifiers { IsStatic = true, Accessibility = Accessibility.Public })
        {
            Body = HandBuiltModel.Block(Run(Invoke(keepIt, 0, new CloneExpression(HandBuiltModel.Node(), Ref(bound))))),
        };
        take.ContextBindingsList.Add(new ContextBinding(f.Engine, "c"));
        var looked = new LocalVariable("c", f.Engine) { IsContextBound = true };
        var look = new Method("Look", task, [], new MemberModifiers { IsStatic = true, IsAsync = true, Accessibility = Accessibility.Public }) { Body = HandBuiltModel.Block(Run(Access(Ref(looked), f.Rpm))) };
        look.ContextBindingsList.Add(new ContextBinding(f.Engine, "c"));
        var e = new LocalVariable("e", f.Engine) { IsContextBound = true };
        var a = Local("a", task);
        var body = HandBuiltModel.Block(new WithBlockStatement(New(f.Engine), HandBuiltModel.Block(Declare(a, Invoke(look, 0)), Run(Invoke(take, 37)), Run(Await(Ref(a)))), e));

        Assert.Equal(expected is null ? [] : [(expected, 37)], Analyze(new OwnershipAnalyzer(), body, member: null).Select(only => (only.Number.Value, Assert.IsType<SourceRange>(only.Location).Offset)).Distinct());
    }

    private IReadOnlyList<Diagnostic> Diagnose(Block body)
    {
        return [.. Analyze(new OwnershipAnalyzer(), body, member: null), .. Analyze(new TierInferenceAnalyzer(), body, member: null)];
    }

    private Method Reader(string name, IMistType returns, bool writes, bool isAsync)
    {
        var bound = new LocalVariable("t", f.Ticket) { IsContextBound = true };
        var body = writes ? HandBuiltModel.Block(Run(Assign(Access(Ref(bound), f.Id), HandBuiltModel.Literal(f.Int32, 2L)))) : HandBuiltModel.Block(Run(Access(Ref(bound), f.Id)));
        var reader = new Method(name, returns, [], new MemberModifiers { IsStatic = true, IsAsync = isAsync, Accessibility = Accessibility.Public }) { Body = body };
        reader.ContextBindingsList.Add(new ContextBinding(f.Ticket, "t"));
        return reader;
    }

    private Method RigReader(string name, bool writes)
    {
        var bound = new LocalVariable("w", f.Rig) { IsContextBound = true };
        var engine = Access(Ref(bound), f.First);
        var body = writes ? HandBuiltModel.Block(Run(Assign(Access(engine, f.Rpm), HandBuiltModel.Literal(f.Int32, 2L)))) : HandBuiltModel.Block(Run(Access(engine, f.Rpm)));
        var reader = new Method(name, f.Int32, [], new MemberModifiers { IsStatic = true, Accessibility = Accessibility.Public }) { Body = body };
        reader.ContextBindingsList.Add(new ContextBinding(f.Rig, "w"));
        return reader;
    }

    private InvocationExpression Read(bool explicitly, int offset = 0)
    {
        return explicitly ? Invoke(peekArg, offset, Ref(tk)) : Invoke(peek, offset);
    }

    private InvocationExpression Write(bool explicitly, int offset = 0)
    {
        return explicitly ? Invoke(bumpArg, offset, Ref(tk, offset)) : Invoke(bump, offset);
    }

    private IReadOnlyList<Diagnostic> Installed(params Statement[] statements)
    {
        return Analyze(new OwnershipAnalyzer(), HandBuiltModel.Block(new WithBlockStatement(New(f.Ticket), HandBuiltModel.Block(statements), tk)), member: null);
    }

    private IReadOnlyList<Diagnostic> Analyze(IProgramAnalyzer analyzer, Block body, Method? member)
    {
        var reads = ContextReads.Of(new AnalysisScope([], [new SourceRoot(body, null, MistAssembly.Synthetic, member)], [], []), f.Model.Interner, new([]));
        using var graphs = FlowGraphs.Enter(new FlowGraphs { Reads = reads });
        return f.Model.Analyze(analyzer, body, member: member);
    }

    private InvocationExpression Await(Expression awaited)
    {
        return new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), awaited, "Drop", f.Int32), [], f.Int32, drop, []);
    }

    private static void AssertAt37(string number, IReadOnlyList<Diagnostic> found, int reports = 1)
    {
        Assert.Equal(reports, found.Count);
        Assert.All(found, only => Assert.Equal((number, 37), (only.Number.Value, Assert.IsType<SourceRange>(only.Location).Offset)));
    }

    private static Method Async(string name, IMistType returns, params Parameter[] parameters)
    {
        return new Method(name, returns, [.. parameters], new MemberModifiers { IsStatic = true, IsAsync = true, Accessibility = Accessibility.Public });
    }

    private static Parameter Tiered(string name, IMistType type, OwnershipKind ownership)
    {
        return new Parameter(name, type, new ParameterModifier(false, false, ownership)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(41) };
    }

    private static InvocationExpression Invoke(Method method, int offset, params Expression[] arguments)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(offset), new MethodReferenceExpression(HandBuiltModel.Node(offset), method), arguments, method.ReturnType, method,
            [.. method.ParametersList.Select(parameter => parameter.Type)])
        {
            InAsyncContext = true,
        };
    }
}