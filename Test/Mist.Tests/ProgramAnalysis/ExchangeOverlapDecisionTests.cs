using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class ExchangeOverlapDecisionTests
{
    private readonly ClassType node = OwnedSlotFragments.Class("Node", new MemberModifiers { IsOwned = true });
    private readonly Field next;

    public ExchangeOverlapDecisionTests()
    {
        next = OwnedSlotFragments.Hold(node, "Next", node);
    }

    [Fact]
    public void AnOperandReachedThroughTheOtherIsHeldByIt()
    {
        var a = Local("a");

        Assert.True(ExchangeDecision.Holds(a, Next(a)));
        Assert.True(ExchangeDecision.Holds(a, Next(Next(a))));
    }

    [Fact]
    public void AFieldDoesNotHoldItsOwnHolder()
    {
        var cur = Local("cur");

        Assert.False(ExchangeDecision.Holds(Next(cur), cur));
    }

    [Fact]
    public void ARefLocalIsHeldThroughTheLocationItAliases()
    {
        var a = Local("a");
        var alias = new LocalVariable("r", node) { IsRef = true };
        var aliased = new LocalReferenceExpression(HandBuiltModel.Node(), alias);
        Expression? referent(LocalVariable local)
        {
            return ReferenceEquals(local, alias) ? a : null;
        }

        Assert.True(ExchangeDecision.Holds(aliased, Next(a), referent));
        Assert.True(ExchangeDecision.SameLocation(aliased, a, referent));
        Assert.False(ExchangeDecision.Holds(aliased, Next(a)));
    }

    [Fact]
    public void DistinctRootsHoldNothingOfEachOther()
    {
        Assert.False(ExchangeDecision.Holds(Local("a"), Next(Local("b"))));
    }

    [Theory]
    [InlineData("field-of-the-source", true)]
    [InlineData("nested-field-of-the-source", true)]
    [InlineData("element-of-the-source", true)]
    [InlineData("field-of-a-ref-local-to-the-source", true)]
    [InlineData("the-source-reached-through-the-receiver", false)]
    [InlineData("ordinary-type", false)]
    [InlineData("unrelated-locations", false)]
    [InlineData("same-location", false)]
    public void ATakesReceiverReachedThroughItsOwnedSourceIsRefused(string shape, bool refused)
    {
        var h = new HandBuiltRefinements();
        var items = OwnedSlotFragments.Hold(node, "Items", h.Sequence());
        var plain = OwnedSlotFragments.Class("Plain", new MemberModifiers());
        var link = OwnedSlotFragments.Hold(plain, "Next", plain);
        var cur = Local("cur");
        var alias = new LocalVariable("r", node) { IsRef = true };
        Expression? referent(LocalVariable local)
        {
            return ReferenceEquals(local, alias) ? cur : null;
        }

        var shared = OwnedSlotFragments.Ref(new LocalVariable("p", plain));
        var (receiver, source) = shape switch
        {
            "field-of-the-source" => ((Expression)Next(cur), (Expression)cur),
            "nested-field-of-the-source" => (Next(Next(cur)), cur),
            "element-of-the-source" => (h.At(OwnedSlotFragments.Access(cur, items), h.Literal(0L)), cur),
            "field-of-a-ref-local-to-the-source" => (Next(OwnedSlotFragments.Ref(alias)), cur),
            "the-source-reached-through-the-receiver" => (cur, Next(cur)),
            "ordinary-type" => (OwnedSlotFragments.Access(shared, link), shared),
            "unrelated-locations" => (Next(Local("a")), Local("b")),
            _ => (cur, cur),
        };

        Assert.Equal(refused, ExchangeDecision.ReceiverReachedThroughSource(receiver, source, new CloneDerivation([node, plain]), referent));
    }

    private LocalReferenceExpression Local(string name)
    {
        return OwnedSlotFragments.Ref(new LocalVariable(name, node));
    }

    private MemberAccessExpression Next(Expression receiver)
    {
        return OwnedSlotFragments.Access(receiver, next);
    }
}