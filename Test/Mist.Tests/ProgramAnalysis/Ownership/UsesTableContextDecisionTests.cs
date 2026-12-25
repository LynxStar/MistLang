using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class UsesTableContextDecisionTests
{
    private readonly NestedFragments n = new();
    private readonly UsesFragments u;

    public UsesTableContextDecisionTests()
    {
        u = n.U;
    }

    [Fact]
    public void EachReadOfTheCalleeIsClosedByTheClauseThatDeclaresItAndAReadNoClauseDeclaresKeepsItsType()
    {
        var pair = OwnedSlotFragments.Class("Pair<,>", new MemberModifiers { IsOwned = true });
        var first = DeclarationFragments.Parameter(pair, pair.Scope, "A");
        var second = DeclarationFragments.Parameter(pair, pair.Scope, "B");
        var reads = MemberSignature.Nothing with
        {
            Reads = [new ContextRead(u.Gauge, Holder.Frozen), new ContextRead(second, Holder.Borrowed), new ContextRead(first, Holder.Frozen)],
        };
        var fetch = n.Static("Fetch", u.F.Int32, reads);
        fetch.ContextBindingsList.Add(new ContextBinding(first, "a"));
        fetch.ContextBindingsList.Add(new ContextBinding(second, "b"));
        var call = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), fetch), [], u.F.Int32, fetch, [])
        {
            ContextTypes = [n.Conn, u.F.Engine],
        };
        var gauges = NestedFragments.With(UsesFragments.Ref(u.Local("g", u.Gauge)), u.Local("y", u.Gauge, Holder.Borrowed), NestedFragments.Run(call));
        var engines = NestedFragments.With(UsesFragments.Ref(u.Local("e", u.F.Engine)), u.Local("x", u.F.Engine, Holder.Borrowed), gauges);
        var scope = NestedFragments.With(UsesFragments.Ref(u.Local("h", n.Conn)), u.Local("c", n.Conn, Holder.Borrowed), engines);

        Assert.Equal(["y:Freeze", "x:Borrow", "c:Freeze"], UsesFragments.Uses(n.At(call, scope)));
    }

    [Fact]
    public void AReadOfAnExtensionViewIsMatchedAgainstItsDeclarationsClausesAndClosedByTheViewsContextTypes()
    {
        var block = new ExtensionBlock("self", "Probe", new Scope(null), null);
        var element = new TypeParameter("T", 0, block.Scope, null);
        block.TypeParametersList.Add(element);
        block.ResolvedReceiverType = element;
        var declaration = n.Static("Fetch", u.F.Int32, NestedFragments.Reading(element, Holder.Frozen));
        declaration.ContextBindingsList.Add(new ContextBinding(element, "seed"));
        var view = ExtensionSpecialization.Close(declaration, block, [n.Conn], new HandBuiltModel().Interner);
        var call = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), view), [], u.F.Int32, view, []);
        var scope = NestedFragments.With(UsesFragments.Ref(u.Local("h", n.Conn)), u.Local("c", n.Conn, Holder.Borrowed), NestedFragments.Run(call));

        Assert.Same(n.Conn, Assert.Single(call.ContextTypes));
        Assert.Equal(["c:Freeze"], UsesFragments.Uses(n.At(call, scope)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnOwnedValueInstalledUnderAnAbstractKeyIsRefusedAsSharedAndItsSourceKeepsItsState(bool named)
    {
        var contract = new AbstractType("IClose", "Probe", new Scope(null), null, null);
        var h = u.Local("h", n.Conn);
        var binding = named ? u.Local("ctx", contract) : null;
        var scope = new WithBlockStatement(UsesFragments.Ref(h), HandBuiltModel.Block(), binding, contract);
        var take = n.Static("Take", u.F.Int32, MemberSignature.Nothing, UsesFragments.Taking("owned", n.Conn));

        var made = Assert.Single(n.At(scope, kind: FlowStepKind.Run));
        var refusal = Assert.Single(made.Refused);
        var walked = n.Walk(HandBuiltModel.Block(scope, NestedFragments.Run(UsesFragments.Call(take, null, UsesFragments.Ref(h)))));

        Assert.Equal(RowReason.Shared, refusal.Reason);
        Assert.Same(scope.Value, refusal.At);
        Assert.Same(named ? binding : contract, refusal.Subject);
        Assert.Same(n.Conn, refusal.ValueType);
        Assert.Same(contract, refusal.TargetType);
        Assert.Empty(made.Uses);
        Assert.Empty(made.Starts);
        Assert.Empty(walked.Uses);
        Assert.Equal([RowReason.Shared], walked.Rows.Select(row => row.Reason));
    }

    [Fact]
    public void TheSharedRefusalOfAnInstallationNamesTheValueItsTypeAndTheKeyAtTheValue()
    {
        var contract = new AbstractType("IClose", "Probe", new Scope(null), null, null);
        var scope = new WithBlockStatement(UsesFragments.Ref(u.Local("page", n.Conn)), HandBuiltModel.Block(), u.Local("ctx", contract), contract);

        var report = ReportFragments.Single(Assert.Single(Assert.Single(n.At(scope, kind: FlowStepKind.Run)).Refused), n.View(scope));

        Assert.Equal("MIST0621", report.Descriptor.Number.Value);
        Assert.Same(scope.Value.Node, report.At);
        Assert.Equal(["'page'", "Conn", "IClose"], ReportFragments.Args(report));
    }

    [Fact]
    public void AKeyThatKeepsTheOwnershipAndAValueThatIsNotOwnedInstallAsTheyDoWithNoKeyWritten()
    {
        var contract = new AbstractType("IClose", "Probe", new Scope(null), null, null);
        var optional = new UnionType([n.Conn, u.F.Model.Type("Void")]);
        var keyed = new WithBlockStatement(UsesFragments.Ref(u.Local("h", n.Conn)), HandBuiltModel.Block(), u.Local("c", n.Conn, Holder.Borrowed), n.Conn);
        var widened = new WithBlockStatement(UsesFragments.Ref(u.Local("k", n.Conn)), HandBuiltModel.Block(), u.Local("m", optional, Holder.Borrowed), optional);
        var ordinary = new WithBlockStatement(UsesFragments.Ref(u.Local("q", contract)), HandBuiltModel.Block(), u.Local("ctx", contract), contract);

        var made = Assert.Single(n.At(keyed, kind: FlowStepKind.Run));

        Assert.Equal(["h:Move"], UsesFragments.Uses(made));
        Assert.Empty(made.Refused);
        Assert.Equal<Place>([new Place(keyed.Binding!)], made.Starts);
        Assert.Equal(["k:Move"], UsesFragments.Uses(n.At(widened, kind: FlowStepKind.Run)));
        Assert.Empty(UsesFragments.Refused(n.At(widened, kind: FlowStepKind.Run)));
        Assert.Empty(UsesFragments.Refused(n.At(ordinary, kind: FlowStepKind.Run)));
        Assert.Empty(UsesFragments.Uses(n.At(ordinary, kind: FlowStepKind.Run)));
    }
}