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
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AReaderThenAWriterPendingTogetherIsRefusedAtTheWriter(bool explicitly)
    {
        var a = Local("a", task);
        var c = Local("c", task);

        AssertAt37("MIST0229", Installed(Declare(a, Read(explicitly)), Declare(c, Write(explicitly, 37)), Run(Await(Ref(a))), Run(Await(Ref(c)))));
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

        AssertAt37("MIST0229", Installed(Declare(a, Write(explicitly)), Declare(c, Write(explicitly, 37)), Run(Await(Ref(a))), Run(Await(Ref(c)))), explicitly ? 2 : 1);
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

    private Method Reader(string name, IMistType returns, bool writes, bool isAsync)
    {
        var bound = new LocalVariable("t", f.Ticket) { IsContextBound = true };
        var body = writes ? HandBuiltModel.Block(Run(Assign(Access(Ref(bound), f.Id), HandBuiltModel.Literal(f.Int32, 2L)))) : HandBuiltModel.Block(Run(Access(Ref(bound), f.Id)));
        var reader = new Method(name, returns, [], new MemberModifiers { IsStatic = true, IsAsync = isAsync, Accessibility = Accessibility.Public }) { Body = body };
        reader.ContextBindingsList.Add(new ContextBinding(f.Ticket, "t"));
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