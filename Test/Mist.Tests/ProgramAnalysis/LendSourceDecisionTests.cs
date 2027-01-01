using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LendFragments;

namespace Mist.Tests.ProgramAnalysis;

public sealed class LendSourceDecisionTests
{
    [Theory]
    [Trait("Tier", "2")]
    [InlineData("local", "owned", false, true)]
    [InlineData("local", "borrowed", false, true)]
    [InlineData("local", "frozen", false, false)]
    [InlineData("parameter", "owned", false, true)]
    [InlineData("parameter", "borrowed", false, true)]
    [InlineData("parameter", "frozen", false, false)]
    [InlineData("local", "owned", true, true)]
    [InlineData("local", "borrowed", true, true)]
    [InlineData("local", "frozen", true, false)]
    [InlineData("parameter", "owned", true, true)]
    [InlineData("parameter", "borrowed", true, true)]
    [InlineData("parameter", "frozen", true, false)]
    [InlineData("this", "borrowed", true, true)]
    [InlineData("this", "frozen", true, false)]
    public void AnOwnedPlaceLendsOnlyTheAccessItsHolderCanGrant(string form, string level, bool field, bool borrowed)
    {
        var u = new UsesFragments();
        var holder = level switch
        {
            "borrowed" => Holder.Borrowed,
            "frozen" => Holder.Frozen,
            _ => Holder.Owner,
        };
        var type = field ? u.Gauge : u.F.Engine;
        var declared = UsesFragments.Taking(level, type);
        var local = new LocalVariable("lender", type)
        {
            Ownership = form == "local" ? declared.Modifier.Ownership : OwnershipKind.Unrestricted,
            Parameter = form == "parameter" ? declared : null,
        };
        Expression receiver = form == "this" ? new ThisExpression(HandBuiltModel.Node(), type) : UsesFragments.Ref(local);
        var source = field ? OwnedSlotFragments.Access(receiver, u.Inner) : receiver;
        var place = form == "this" ? BodyView.ThisPlace : new Place(local);
        var expected = field ? place.Field(u.Inner) : place;
        var enclosing = u.Method(u.Gauge, "Check", u.F.Int32, ThisTier.None);
        var tiers = new BodyTiers(new CheckedBody(enclosing, [], holder));
        var borrow = ask("borrowed");
        var freeze = ask("frozen");

        Assert.Equal((expected, holder, UseAction.Borrow), (borrow.Place, borrow.Holder, borrow.Action));
        Assert.Equal((expected, holder, UseAction.Freeze), (freeze.Place, freeze.Holder, freeze.Action));
        Assert.Equal(borrowed, OwnershipWalk.Judge(OwnershipState.Empty, borrow) is null);
        Assert.Null(OwnershipWalk.Judge(OwnershipState.Empty, freeze));

        Use ask(string tier)
        {
            var call = UsesFragments.Call(u.Static("Take", u.F.Int32, UsesFragments.Taking(tier, u.F.Engine)), null, source);
            var view = u.View(call) with { This = holder, TierOf = tiers.Of };

            return Assert.Single(UsesTable.Of(new FlowStep(FlowStepKind.Evaluate, call), view).SelectMany(row => row.Uses));
        }
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false)]
    [InlineData(true)]
    public void AConstructionAndAnOwnedCallResultStandAsTemporaryOwners(bool call)
    {
        var box = HandBuiltModel.OwnedClass("Box");
        var member = new Method("Make", box, [], new MemberModifiers { IsStatic = true })
        {
            ReturnOwnership = OwnershipKind.Owned,
        };
        Expression source = call ? Call(member) : Fresh(box);
        var view = new BodyView(new FlowGraphs(), _ => Holder.Owner, Holder.ReadonlyRef, _ => null, Signatures.Empty, new([box]));

        var stands = UsesTable.Operand(source, view);

        Assert.Equal(StandsAs.Temporary, stands.As);
        Assert.Equal(new Place(source), Assert.Single(stands.Places));
    }
}