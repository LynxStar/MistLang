using Mist.ProgramAnalysis.Rules;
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
        Assert.False(ExchangeDecision.Holds(Next(a), a));
    }

    [Fact]
    public void ATakeIntoAFieldOfItsOwnSourceIsHeldButATakeOfAFieldIntoItsHolderIsNot()
    {
        var cur = Local("cur");

        Assert.True(ExchangeDecision.Holds(cur, Next(cur)));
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
    public void AFieldOfAPatternVariableIsHeldByThePlaceTheVariableBinds()
    {
        var a = Local("a");
        var n = Local("n");
        var m = Local("m");
        var scrutinees = new Dictionary<LocalVariable, Expression> { [n.Local] = a, [m.Local] = Next(n) };
        Expression? bound(LocalVariable local)
        {
            return scrutinees.GetValueOrDefault(local);
        }

        Assert.True(ExchangeDecision.Holds(a, Next(n), bound));
        Assert.True(ExchangeDecision.Holds(a, Next(m), bound));
        Assert.False(ExchangeDecision.Holds(a, Next(n)));
    }

    [Fact]
    public void DistinctRootsHoldNothingOfEachOther()
    {
        Assert.False(ExchangeDecision.Holds(Local("a"), Next(Local("b"))));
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