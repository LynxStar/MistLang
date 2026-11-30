using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// Ownership-v3 Requirement 20 over hand-built bodies, rule by rule: the tier a clause binding's uses need however they reach
/// the value (20.4, 20.8), the installed value of any owned type (20.1), function values (20.6), installations over a lease
/// (20.8), the lease a reader holds for its whole call (20.5) and the member a report names (20.9). Each refusal has its
/// argument twin or admitted twin beside it.
/// </summary>
[Trait("Tier", "2")]
public sealed class ContextLeaseRuleTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly IMistType task;
    private readonly Method drop;
    private readonly Method peek;
    private readonly Method peekNow;
    private readonly Method bumpNow;
    private readonly LocalVariable tk;

    public ContextLeaseRuleTests()
    {
        var definition = f.Model.Type("Task<>");
        definition.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant, IsIntrinsic = true };
        drop = new Method("Drop", f.Int32, [], new MemberModifiers { IsIntrinsic = true }) { DeclaringType = definition };
        definition.MethodsList.Add(drop);
        task = f.Model.Interner.GetOrCreateConstructedType(definition, [f.Int32]);
        peek = Reader("Peek", f.Ticket, f.Id, task, writes: false, isAsync: true);
        peekNow = Reader("PeekNow", f.Ticket, f.Id, f.Int32, writes: false, isAsync: false);
        bumpNow = Reader("BumpNow", f.Ticket, f.Id, f.Int32, writes: true, isAsync: false);
        tk = Local("tk", f.Ticket);
    }

    [Theory]
    [InlineData("direct", true)]
    [InlineData("direct", false)]
    [InlineData("alias", true)]
    [InlineData("alias", false)]
    [InlineData("pattern alias", true)]
    [InlineData("pattern alias", false)]
    [InlineData("field view installed", true)]
    [InlineData("field view installed", false)]
    [InlineData("this installed", true)]
    [InlineData("this installed", false)]
    public void AClauseBindingIsLentBorrowedExactlyWhenItsUsesChangeTheValue(string form, bool changes)
    {
        var bound = new LocalVariable("r", f.Rig) { IsContextBound = true };
        var engineReader = Reader(changes ? "BumpEngine" : "PeekEngine", f.Engine, f.Rpm, f.Int32, writes: changes, isAsync: false);
        var rigReader = Reader(changes ? "BumpRig" : "PeekRig", f.Rig, f.First, f.Int32, writes: changes, isAsync: false);
        var roots = new List<SourceRoot>();
        Block body;

        switch(form)
        {
            case "direct":
                body = HandBuiltModel.Block(Change(Ref(bound), changes));
                break;

            case "alias":
                var alias = Local("d", f.Rig, infers: true);
                body = HandBuiltModel.Block(Declare(alias, Ref(bound)), Change(Ref(alias), changes));
                break;

            case "pattern alias":
                var named = Local("d", f.Rig, infers: true);
                var test = new IsPatternExpression(HandBuiltModel.Node(), Ref(bound), new TypeTestPattern(HandBuiltModel.Node(), f.Rig, named), f.Int32);
                body = HandBuiltModel.Block(new IfStatement(test, HandBuiltModel.Block(Change(Ref(named), changes)), null));
                break;

            case "field view installed":
                body = HandBuiltModel.Block(new WithBlockStatement(Access(Ref(bound), f.First), HandBuiltModel.Block(Run(Invoke(engineReader, 0)))));
                break;

            default:
                var work = new Method("Work", f.Void, [], DeclarationFragments.Public)
                {
                    DeclaringType = f.Rig,
                    Body = HandBuiltModel.Block(new WithBlockStatement(This(f.Rig), HandBuiltModel.Block(Run(Invoke(rigReader, 0))))),
                };
                f.Rig.MethodsList.Add(work);
                roots.Add(new SourceRoot(work.Body!, f.Rig, MistAssembly.Synthetic, work));
                body = HandBuiltModel.Block(Run(CallOn(Ref(bound), work)));
                break;
        }

        var reader = new Method("R", f.Void, [], new MemberModifiers { IsStatic = true, Accessibility = Accessibility.Public }) { Body = body };
        reader.ContextBindingsList.Add(new ContextBinding(f.Rig, "r"));
        roots.Add(new SourceRoot(body, null, MistAssembly.Synthetic, reader));

        var reads = ContextReads.Of(new AnalysisScope([f.Rig], [.. roots], [], []), f.Model.Interner, new([]));

        var read = Assert.Single(reads.ReadsOf(reader), read => ReferenceEquals(read.Key, f.Rig));
        Assert.Equal(changes ? ThisTier.Borrowed : ThisTier.Frozen, read.Tier);
    }

    [Theory]
    [InlineData("plain owned class")]
    [InlineData("owned struct")]
    [InlineData("generic owned class")]
    public void DroppingAnInstalledValueOfAnyOwnedTypeThroughItsBindingIsRefusedOnce(string kind)
    {
        var (type, dropping) = Dropped(kind);
        var bound = new LocalVariable("r", type) { IsContextBound = true };

        var found = Analyze(new OwnershipAnalyzer(), HandBuiltModel.Block(new WithBlockStatement(New(type), HandBuiltModel.Block(Run(CallOn(Ref(bound, 37), dropping, 37))), bound)), member: null);

        AssertAt37("MIST0479", found);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AReaderCannotDropTheValueItsCallersWithInstalledButMayReadIt(bool drops)
    {
        var (type, dropping) = Dropped("plain owned class");
        var bound = new LocalVariable("c", type) { IsContextBound = true };
        var body = HandBuiltModel.Block(Run(drops ? CallOn(Ref(bound, 37), dropping, 37) : Access(Ref(bound), f.Rpm)));
        var reader = new Method("R", f.Void, [], new MemberModifiers { IsStatic = true, Accessibility = Accessibility.Public }) { Body = body };
        reader.ContextBindingsList.Add(new ContextBinding(type, "c"));

        var found = Analyze(new OwnershipAnalyzer(), body, reader);

        if(drops)
        {
            AssertAt37("MIST0479", found);
        }
        else
        {
            Assert.Empty(found);
        }
    }

    [Theory]
    [InlineData("method group")]
    [InlineData("local function")]
    [InlineData("argument twin")]
    public void AFunctionValueThatReadsTheInstalledValueCapturesItsLease(string form)
    {
        var function = new Method("Local", f.Int32, [], default) { Body = HandBuiltModel.Block(new ReturnStatement(Invoke(peekNow, 0), f.Int32)) };
        Statement[] inside = form switch
        {
            "method group" => [Run(new FunctionReferenceExpression(HandBuiltModel.Node(37), null, Reader("PeekNow", f.Ticket, f.Id, f.Int32, writes: false, isAsync: false, f.Counter), new FunctionType([], f.Int32)))],
            "local function" => [new LocalFunctionStatement(function, []), Run(new FunctionReferenceExpression(HandBuiltModel.Node(37), null, function, new FunctionType([], f.Int32)))],
            _ => [Run(Lambda(Invoke(Static("PeekArg", f.Int32, Parameter("t", f.Ticket, OwnershipKind.Frozen)), 0, Ref(tk)), 37))],
        };

        var found = Analyze(new EscapeAnalyzer(), Installed(inside), member: null);

        var only = Assert.Single(found);
        Assert.Equal("MIST0269", only.Number.Value);
        if(form != "argument twin")
        {
            Assert.Contains($"in a {form}: 'PeekNow' reads it from context as a Ticket", only.Message, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("lambda installing its own")]
    [InlineData("local function only called")]
    public void AFunctionThatReadsOnlyWhatItInstallsOrIsOnlyCalledCapturesNothing(string form)
    {
        var function = new Method("Local", f.Int32, [], default) { Body = HandBuiltModel.Block(new ReturnStatement(Invoke(peekNow, 0), f.Int32)) };
        var own = Local("own", f.Ticket);
        Statement[] inside = form == "local function only called"
            ? [new LocalFunctionStatement(function, []), Run(new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), function), [], f.Int32, function, []))]
            : [Run(new LambdaExpression(HandBuiltModel.Node(37), [], null, HandBuiltModel.Block(new WithBlockStatement(New(f.Ticket), HandBuiltModel.Block(Run(Invoke(peekNow, 0))), own)), false, new FunctionType([], f.Void)))];

        Assert.Empty(Analyze(new EscapeAnalyzer(), Installed(inside), member: null));
    }

    [Theory]
    [InlineData(OwnershipKind.Frozen, false, true)]
    [InlineData(OwnershipKind.Frozen, false, false)]
    [InlineData(OwnershipKind.Borrowed, false, true)]
    [InlineData(OwnershipKind.Unrestricted, true, false)]
    [InlineData(OwnershipKind.Unrestricted, true, true)]
    public void AReadUnderAnInstalledLeaseIsNoStrongerThanTheLease(OwnershipKind ownership, bool readonlyRef, bool writes)
    {
        var parameter = new Parameter("p", f.Ticket, new ParameterModifier(readonlyRef, readonlyRef, ownership));
        var body = HandBuiltModel.Block(new WithBlockStatement(Ref(Bound(parameter)), HandBuiltModel.Block(Run(Invoke(writes ? bumpNow : peekNow, 37)))));
        var use = new Method("Use", f.Void, [parameter], new MemberModifiers { IsStatic = true, Accessibility = Accessibility.Public }) { Body = body };
        var twin = new Method("UseArg", f.Void, [parameter], new MemberModifiers { IsStatic = true, Accessibility = Accessibility.Public })
        {
            Body = HandBuiltModel.Block(Run(Invoke(Static(writes ? "BumpArg" : "PeekArg", f.Int32, Parameter("t", f.Ticket, writes ? OwnershipKind.Borrowed : OwnershipKind.Frozen)), 37, Ref(Bound(parameter), 37)))),
        };

        var found = Analyze(new TierAnalyzer(), body, use);
        var twinFound = Analyze(new TierAnalyzer(), twin.Body!, twin);

        Assert.Equal(writes && ownership != OwnershipKind.Borrowed ? ["MIST0230"] : [], found.Select(found => found.Number.Value));
        Assert.Equal(readonlyRef && !writes ? ["MIST0230"] : found.Select(found => found.Number.Value), twinFound.Select(found => found.Number.Value));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AReaderCannotChangeItsHeldValueWhileATaskItStartedHoldsTheLease(bool explicitly)
    {
        var parameter = Parameter("t", f.Ticket, OwnershipKind.Borrowed);
        var bound = explicitly ? Bound(parameter) : new LocalVariable("t", f.Ticket) { IsContextBound = true };
        var a = Local("a", task);
        var started = explicitly ? Invoke(Async("PeekArg", task, Parameter("t", f.Ticket, OwnershipKind.Frozen)), 0, Ref(bound)) : Invoke(peek, 0);
        var body = HandBuiltModel.Block(Declare(a, started), Run(Assign(Access(Ref(bound, 37), f.Id, 37), HandBuiltModel.Literal(f.Int32, 2L))), Run(Await(Ref(a))));
        var mid = new Method("Mid", f.Void, explicitly ? [parameter] : [], new MemberModifiers { IsStatic = true, IsAsync = true, Accessibility = Accessibility.Public }) { Body = body };
        if(!explicitly)
        {
            mid.ContextBindingsList.Add(new ContextBinding(f.Ticket, "t"));
        }

        AssertAt37("MIST0229", Analyze(new OwnershipAnalyzer(), body, mid));
    }

    [Fact]
    public void AMemberWithNoClauseMayAwaitAReadersTaskInsideItsOwnCall()
    {
        var a = Local("a", task);
        var body = HandBuiltModel.Block(Declare(a, Invoke(peek, 0)), Run(Await(Ref(a))));
        var mid = new Method("Mid", f.Void, [], new MemberModifiers { IsStatic = true, IsAsync = true, Accessibility = Accessibility.Public }) { Body = body };

        Assert.Empty(Analyze(new OwnershipAnalyzer(), body, mid));
    }

    [Fact]
    public void AReportNamesTheMemberWithTheClauseThatAPlainMemberReachesAndTheContextType()
    {
        var mid = new Method("Mid", f.Int32, [], new MemberModifiers { IsStatic = true, Accessibility = Accessibility.Public }) { Body = HandBuiltModel.Block(Run(Invoke(bumpNow, 0))) };
        var a = Local("a", task);
        var body = Installed(Declare(a, Invoke(peek, 0)), Run(Invoke(mid, 37)), Run(Await(Ref(a))));

        var found = Analyze(new OwnershipAnalyzer(), body, member: null, new SourceRoot(mid.Body!, null, MistAssembly.Synthetic, mid));

        Assert.Equal(2, found.Count);
        Assert.All(found, only =>
        {
            Assert.Equal("MIST0229", only.Number.Value);
            Assert.EndsWith("'BumpNow' reads it from context as a Ticket.", only.Message, StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData("filler")]
    [InlineData("default body")]
    [InlineData("neither")]
    public void ACallDispatchedThroughAnAbstractSlotReadsWhatAnyMemberItCanRunReads(string reads)
    {
        var declarations = new DeclarationFragments();
        var contract = declarations.Abstract("Source");
        var slot = new Method("Read", f.Int32, [], DeclarationFragments.Public)
        {
            DeclaringType = contract,
            Scope = new Scope(contract.Scope),
            Body = reads == "default body" ? HandBuiltModel.Block(new ReturnStatement(Invoke(peekNow, 0), f.Int32)) : null,
        };
        contract.MethodsList.Add(slot);
        var filling = declarations.Class("Impl");
        filling.BaseAbstractTypes.Add(contract);
        var filler = new Method("Read", f.Int32, [], DeclarationFragments.Public)
        {
            DeclaringType = filling,
            Scope = new Scope(filling.Scope),
            Body = HandBuiltModel.Block(new ReturnStatement(reads == "filler" ? Invoke(peekNow, 0) : HandBuiltModel.Literal(f.Int32, 1L), f.Int32)),
        };
        filling.MethodsList.Add(filler);
        var source = Local("s", contract);
        var call = CallOn(Ref(source), slot, 37);
        var body = Installed(Declare(source, New(filling)), Run(call));
        SourceRoot[] roots = [new(body, null, MistAssembly.Synthetic, null), new(filler.Body!, filling, MistAssembly.Synthetic, filler), .. slot.Body is { } defaulted ? [new SourceRoot(defaulted, contract, MistAssembly.Synthetic, slot)] : Array.Empty<SourceRoot>()];

        var found = ContextReads.Of(new AnalysisScope([contract, filling], roots, [], []), f.Model.Interner, new([]));

        Assert.Equal(reads == "neither" ? 0 : 1, found.ReadsOf(slot).Count);
        Assert.Equal(reads == "neither" ? 0 : 1, found.ArgumentsOf(call).Count);
    }

    [Theory]
    [InlineData("owned", "MIST0612")]
    [InlineData("ordinary", null)]
    [InlineData("own with", null)]
    public void AFillOfADotNetClassSlotThatReadsAnOwnedValueFromContextIsRefusedAtItsDeclaration(string reads, string? expected)
    {
        var natives = new NativeSlotFragments();
        var clr = NativeSlotFragments.Projected("Hooked");
        _ = NativeSlotFragments.Slot(clr, "Hook", NativeSlotKind.Defaulted, natives.Text, Accessibility.Protected);
        var mine = natives.Source("Mine", clr);
        var reader = Reader("PeekNow", reads == "ordinary" ? f.Counter : f.Ticket, reads == "ordinary" ? f.Count : f.Id, f.Int32, writes: false, isAsync: false, mine);
        mine.MethodsList.Add(reader);
        Statement read = Run(Invoke(reader, 0));
        var filler = new Method("Hook", natives.Text, [], new MemberModifiers { Accessibility = Accessibility.Protected })
        {
            DeclarationNode = HandBuiltModel.Node(37),
            DeclaringType = mine,
            Scope = new Scope(mine.Scope),
            Body = HandBuiltModel.Block(reads == "own with" ? new WithBlockStatement(New(f.Ticket), HandBuiltModel.Block(read), Local("own", f.Ticket)) : read),
        };
        mine.MethodsList.Add(filler);
        var summary = ContextReads.Of(new AnalysisScope([mine], [new SourceRoot(filler.Body!, mine, MistAssembly.Synthetic, filler)], [], []), f.Model.Interner, new([]));

        using var graphs = FlowGraphs.Enter(new FlowGraphs { Reads = summary });
        var found = natives.Built.Analyze(new ContextAnalyzer(), filler.Body, natives.Types, mine, filler);

        Assert.Equal(expected is null ? [] : [expected], found.Select(finding => finding.Number.Value));
        if(expected is not null)
        {
            Assert.Equal(37, Assert.IsType<SourceRange>(found[0].Location).Offset);
        }
    }

    [Fact]
    public void AFillOfADotNetInterfaceMemberThatReadsAnOwnedValueFromContextIsRefusedAtItsDeclarationAndWhereItReads()
    {
        var declarations = new DeclarationFragments();
        var contract = new AbstractType("IHook", "Clr", new Scope(null), null, null) { Assembly = MistAssembly.Ambient, Modifiers = DeclarationFragments.Public };
        contract.MethodsList.Add(new Method("Hook", f.Int32, [], new MemberModifiers { Accessibility = Accessibility.Public, IsClrProjected = true }) { DeclaringType = contract, Scope = new Scope(contract.Scope) });
        var mine = declarations.Class("Mine");
        mine.BaseAbstractTypes.Add(contract);
        var reader = Reader("PeekNow", f.Ticket, f.Id, f.Int32, writes: false, isAsync: false, mine);
        mine.MethodsList.Add(reader);
        var filler = new Method("Hook", f.Int32, [], DeclarationFragments.Public)
        {
            DeclarationNode = HandBuiltModel.Node(30),
            DeclaringType = mine,
            Scope = new Scope(mine.Scope),
            Body = HandBuiltModel.Block(new ReturnStatement(Invoke(reader, 37), f.Int32)),
        };
        mine.MethodsList.Add(filler);
        var summary = ContextReads.Of(new AnalysisScope([mine], [new SourceRoot(filler.Body!, mine, MistAssembly.Synthetic, filler)], [], []), f.Model.Interner, new([]));

        using var graphs = FlowGraphs.Enter(new FlowGraphs { Reads = summary });
        var found = f.Model.Analyze(new ContextAnalyzer(), filler.Body, [mine], mine, filler);

        Assert.Equal([("MIST0612", 30), ("MIST0129", 37)], found.Select(diagnostic => (diagnostic.Number.Value, Assert.IsType<SourceRange>(diagnostic.Location).Offset)));
    }

    [Fact]
    public void ADisposeOfAStandardEnumeratorConformerThatReadsAnOwnedValueFromContextIsRefusedAtItsDeclaration()
    {
        var declarations = new DeclarationFragments();
        var enumerator = new AbstractType("IEnumerator<>", "Standard", new Scope(null), null, null) { Modifiers = DeclarationFragments.Public };
        var mine = declarations.Class("Mine");
        mine.BaseAbstractTypes.Add(enumerator);
        var reader = Reader("PeekNow", f.Ticket, f.Id, f.Int32, writes: false, isAsync: false, mine);
        mine.MethodsList.Add(reader);
        var dispose = new Method("Dispose", f.Void, [], DeclarationFragments.Public)
        {
            DeclarationNode = HandBuiltModel.Node(30),
            DeclaringType = mine,
            Scope = new Scope(mine.Scope),
            Body = HandBuiltModel.Block(new ExpressionStatement(Invoke(reader, 37))),
        };
        mine.MethodsList.Add(dispose);
        var summary = ContextReads.Of(new AnalysisScope([mine], [new SourceRoot(dispose.Body!, mine, MistAssembly.Synthetic, dispose)], [], []), f.Model.Interner, new([]));

        using var graphs = FlowGraphs.Enter(new FlowGraphs { Reads = summary });
        var found = f.Model.Analyze(new ContextAnalyzer(), dispose.Body, [mine], mine, dispose);

        Assert.Equal([("MIST0612", 30)], found.Select(diagnostic => (diagnostic.Number.Value, Assert.IsType<SourceRange>(diagnostic.Location).Offset)));
    }

    [Fact]
    public void ALambdaWhoseReadHasNoValueInContextIsRefusedForTheMissingContextAndForTheCapture()
    {
        var holder = Class("Holder", default);
        var reader = Reader("PeekNow", f.Ticket, f.Id, f.Int32, writes: false, isAsync: false, holder);
        holder.MethodsList.Add(reader);
        var body = HandBuiltModel.Block(Run(Lambda(Invoke(reader, 37), 0)));
        var reads = ContextReads.Of(new AnalysisScope([holder], [new SourceRoot(body, null, MistAssembly.Synthetic, null)], [], []), f.Model.Interner, new([]));
        using var graphs = FlowGraphs.Enter(new FlowGraphs { Reads = reads });

        var found = f.Model.Analyze(new ContextAnalyzer(), body, [holder]).Concat(f.Model.Analyze(new EscapeAnalyzer(), body, [holder]));

        Assert.Equal(["MIST0129", "MIST0269"], found.Select(diagnostic => diagnostic.Number.Value));
    }

    [Fact]
    public void AChangeThatAnInstallationOfThisNeedsIsReportedNamingTheReader()
    {
        var bumpRig = Reader("BumpRig", f.Rig, f.First, f.Int32, writes: true, isAsync: false);
        var work = new Method("Work", f.Void, [], DeclarationFragments.Public)
        {
            DeclaringType = f.Rig,
            Body = HandBuiltModel.Block(new WithBlockStatement(This(f.Rig), HandBuiltModel.Block(Run(Invoke(bumpRig, 0))))),
        };
        f.Rig.MethodsList.Add(work);
        var x = Local("x", f.Rig);
        var frozen = Local("g", f.Rig, OwnershipKind.Frozen);
        var body = HandBuiltModel.Block(Declare(x, New(f.Rig)), Declare(frozen, Ref(x)), Run(CallOn(Ref(x, 37), work, 37)), Run(Access(Ref(frozen), f.First)));

        var found = Analyze(new OwnershipAnalyzer(), body, member: null, new SourceRoot(work.Body!, f.Rig, MistAssembly.Synthetic, work));

        var only = Assert.Single(found);
        Assert.Equal("MIST0229", only.Number.Value);
        Assert.EndsWith("'BumpRig' reads it from context as a Rig.", only.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnOwnedClauseBindingIsABorrowedRootAndAnOrdinaryOneIsNoRoot()
    {
        var owned = new LocalVariable("e", f.Engine) { IsContextBound = true };
        var ordinary = new LocalVariable("c", f.Counter) { IsContextBound = true };

        Assert.Equal(RootTier.Borrowed, RootTiers.Of(owned, LocalOwnership.Empty, new ThisTiers()));
        Assert.Null(RootTiers.Of(ordinary, LocalOwnership.Empty, new ThisTiers()));
    }

    private (IMistType Type, Method Drop) Dropped(string kind)
    {
        MemberType declaring = kind switch
        {
            "owned struct" => f.Vec2,
            "generic owned class" => f.Shelf,
            _ => f.Engine,
        };
        var dropping = new Method("Drop", f.Void, [], DeclarationFragments.Public) { DeclaringType = declaring, Body = HandBuiltModel.Block() };
        declaring.MethodsList.Add(dropping);
        var type = kind == "generic owned class" ? f.Model.Interner.GetOrCreateConstructedType(f.Shelf, [f.Engine]) : (IMistType)declaring;
        return (type, dropping);
    }

    private ExpressionStatement Change(Expression rig, bool changes)
    {
        return Run(changes ? Assign(Access(rig, f.First), New(f.Engine)) : Access(rig, f.First));
    }

    private Block Installed(params Statement[] statements)
    {
        return HandBuiltModel.Block(new WithBlockStatement(New(f.Ticket), HandBuiltModel.Block(statements), tk));
    }

    private IReadOnlyList<Diagnostic> Analyze(IProgramAnalyzer analyzer, Block body, Method? member, params SourceRoot[] roots)
    {
        var reads = ContextReads.Of(new AnalysisScope([], [new SourceRoot(body, null, MistAssembly.Synthetic, member), .. roots], [], []), f.Model.Interner, new([]));
        using var graphs = FlowGraphs.Enter(new FlowGraphs { Reads = reads });
        return f.Model.Analyze(analyzer, body, member: member);
    }

    private LambdaExpression Lambda(Expression result, int offset)
    {
        return new LambdaExpression(HandBuiltModel.Node(offset), [], result, null, false, new FunctionType([], f.Int32));
    }

    private Method Reader(string name, IMistType key, Field field, IMistType returns, bool writes, bool isAsync, ConcreteType? declaring = null)
    {
        var bound = new LocalVariable("t", key) { IsContextBound = true };
        var body = writes ? HandBuiltModel.Block(Run(Assign(Access(Ref(bound), field), field.Type == f.Int32 ? HandBuiltModel.Literal(f.Int32, 2L) : New(field.Type))))
            : HandBuiltModel.Block(Run(Access(Ref(bound), field)));
        var reader = new Method(name, returns, [], new MemberModifiers { IsStatic = true, IsAsync = isAsync, Accessibility = Accessibility.Public }) { Body = body, DeclaringType = declaring };
        reader.ContextBindingsList.Add(new ContextBinding(key, "t"));
        return reader;
    }

    private InvocationExpression Await(Expression awaited)
    {
        return new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), awaited, "Drop", f.Int32), [], f.Int32, drop, []);
    }

    private static void AssertAt37(string number, IReadOnlyList<Diagnostic> found)
    {
        var only = Assert.Single(found);
        Assert.Equal(number, only.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(only.Location).Offset);
    }

    private static Method Async(string name, IMistType returns, params Parameter[] parameters)
    {
        return new Method(name, returns, [.. parameters], new MemberModifiers { IsStatic = true, IsAsync = true, Accessibility = Accessibility.Public });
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