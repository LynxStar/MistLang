using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Backend.ValueRouteProbes;
using static Mist.Tests.Helpers.FrameFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class LastingReadEmissionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly ClassType ring;
    private readonly AbstractType sized;
    private readonly TypeParameter capacity;
    private readonly TypeParameter n;
    private readonly StructType view = new("View", "Probe", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsRef = true } };

    public LastingReadEmissionTests()
    {
        ring = Ring(slots, out capacity);
        sized = (AbstractType)HandBuiltSlots.Generic(new AbstractType("ISized<>", "Probe", new Scope(null), null, null), "N", slots.Int);
        sized.Modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
        TypeParameterDomainResolver.ProjectValues(sized);
        n = sized.TypeParametersList[0];
    }

    [Theory]
    [InlineData("abstract", true, "(new int[] { 2 })[0]")]
    [InlineData("type", true, "(new int[] { 2 })[0]")]
    [InlineData("class", true, "k.__Capacity")]
    [InlineData("class of a call", false, "(new int[] { (Make() switch { _ => ")]
    public void AReadLentToAReboundRefIsWrittenSoThatItLastsWhateverItsRoute(string through, bool routed, string expected)
    {
        var read = Read(through);

        Assert.StartsWith(expected, Rebound(read, routed), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("abstract")]
    [InlineData("type")]
    [InlineData("class")]
    public void AReadWrittenAsAGetterIsLentToAReboundRefAsItIs(string through)
    {
        var read = Read(through);

        Assert.DoesNotContain("new int[]", Rebound(read, routed: false), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    public void AClassSlotLentToAStoredViewIsHeldOnlyWhereAGettersResultWouldEndTooSoon(bool nested, bool routed, bool held)
    {
        var read = Read("class");
        var (v, h) = (Local("v", view), Local("h", view));
        var indexed = new IndexExpression(HandBuiltModel.Node(), Ref(h), read, view)
        {
            Indexer = new Indexer(view, [Borrowed()], default) { DeclaringType = view },
            ParameterType = slots.Int,
        };
        var stack = new StackallocExpression(HandBuiltModel.Node(), slots.Int, HandBuiltModel.Literal(slots.Int, 1L), view);
        Statement store = new ExpressionStatement(new AssignmentExpression(HandBuiltModel.Node(), Ref(v), indexed, view));
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(v, stack), new LocalDeclarationStatement(h, Ref(v)), nested ? HandBuiltModel.Block(store) : store);

        var emitted = Emitted(read, body, routed);

        Assert.Equal(held, emitted.StartsWith("(new int[] { ", StringComparison.Ordinal));
    }

    private string Rebound(Expression read, bool routed)
    {
        var alias = Local("alias", slots.Int, isRef: true);
        var owner = HandBuiltModel.Class("Owner");
        var indexed = new IndexExpression(HandBuiltModel.Node(), Ref(Local("c", owner)), read, slots.Int)
        {
            Indexer = new Indexer(slots.Int, [Borrowed()], new MemberModifiers { IsRef = true }) { DeclaringType = owner },
            ParameterType = slots.Int,
        };
        var body = HandBuiltModel.Block(
            new LocalDeclarationStatement(alias, Ref(Parameter("p", slots.Int, byRef: true))), new RefRebindStatement(HandBuiltModel.Node(), Ref(alias), indexed));
        return Emitted(read, body, routed);
    }

    private string Emitted(Expression read, Block body, bool routed)
    {
        using var routes = SlotRoutes.Enter(routed ? [capacity, n] : []);
        var graphs = new FlowGraphs();
        using var lifetime = LifetimeLowering.Enter(new LifetimePlan(graphs, new Dictionary<LocalVariable, LocalDeclarationStatement>())
        {
            RefScopes = RefLocalScopes.Of(body, graphs.Compounds),
            StoredSlots = new(() => RefLocalScopes.StoredSlots(body, graphs.Compounds)),
        });
        return Emit(read);
    }

    private MemberAccessExpression Read(string through)
    {
        var closed = slots.Closed(ring, slots.Literal(2));
        return through switch
        {
            "abstract" => slot(Ref(Local("w", slots.Closed(sized, slots.Literal(2)))), new TypeResult(n)),
            "type" => slot(new TypeReferenceExpression(HandBuiltModel.Node(), closed), new PropertyResult(capacity.ValueProperty!, closed, [])),
            "class" => slot(Ref(Local("k", closed)), new TypeResult(capacity)),
            _ => slot(Call(Static("Make", closed), [], [], []), new TypeResult(capacity)),
        };

        MemberAccessExpression slot(Expression receiver, LookupResult member)
        {
            return new MemberAccessExpression(HandBuiltModel.Node(), receiver, through == "abstract" ? "N" : "Capacity", slots.Int, member: member);
        }
    }

    private Parameter Borrowed()
    {
        return new Parameter("i", slots.Int, new ParameterModifier(true, true, OwnershipKind.Unrestricted, ByRefDirection.In));
    }
}