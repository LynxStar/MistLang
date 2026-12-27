using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

public sealed class ArgumentGrantDecisionTests
{
    [Theory]
    [Trait("Tier", "2")]
    [InlineData("as", OwnershipKind.Frozen, false)]
    [InlineData("cast", OwnershipKind.Frozen, false)]
    [InlineData("implicit", OwnershipKind.Frozen, false)]
    [InlineData("switch", OwnershipKind.Frozen, false)]
    [InlineData("coalesce", OwnershipKind.Frozen, false)]
    [InlineData("as", OwnershipKind.Borrowed, true)]
    [InlineData("cast", OwnershipKind.Borrowed, true)]
    [InlineData("implicit", OwnershipKind.Borrowed, true)]
    [InlineData("switch", OwnershipKind.Borrowed, true)]
    [InlineData("coalesce", OwnershipKind.Borrowed, true)]
    public void AConvertedOrSelectedArgumentCanOnlyGrantItsOriginalRights(string shape, OwnershipKind written, bool grants)
    {
        var f = new LifetimeFragments();
        var lender = f.Local("lender", ownership: written);
        var source = Ref(lender);
        var value = shape is "switch" or "coalesce" ? f.Selected(shape, source, Ref(lender)) : Converted(source, shape);

        AssertGrant(f, lender, value, "borrowed", grants ? Holder.Borrowed : Holder.Frozen, UseAction.Borrow, grants);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AnUndeclaredLocalDefaultsToOwner()
    {
        var local = new LocalVariable("local", HandBuiltModel.Class("Value"));
        var tiers = new BodyTiers(new CheckedBody(new object(), [], Holder.Frozen));

        Assert.Equal(Holder.Owner, tiers.Of(local));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("frozen", "frozen", true)]
    [InlineData("frozen", "borrowed", false)]
    [InlineData("borrowed", "owned", false)]
    public void ADeclaredParameterHolderCanOnlyGrantItsRights(string held, string required, bool grants)
    {
        var f = new LifetimeFragments();
        var holder = held == "frozen" ? Holder.Frozen : Holder.Borrowed;
        var action = required switch
        {
            "frozen" => UseAction.Freeze,
            "borrowed" => UseAction.Borrow,
            _ => UseAction.Move,
        };
        var parameter = UsesFragments.Taking(held, f.Token);
        var value = new LocalVariable("value", f.Token) { Parameter = parameter };

        AssertGrant(f, value, Ref(value), required, holder, action, grants);
    }

    private static void AssertGrant(LifetimeFragments f, LocalVariable lender, Expression value, string required, Holder holder, UseAction action, bool grants)
    {
        var parameter = UsesFragments.Taking(required, lender.Type);
        var member = OwnedSlotFragments.Static("Lend", f.Void, parameter);
        var tiers = new BodyTiers(new CheckedBody(member, [], Holder.Owner));
        var view = new BodyView(new FlowGraphs(), tiers.Of, Holder.Owner, _ => null, Signatures.Empty, new([f.Token]));
        var calls = UsesTable.CallOf(member, MemberSignature.Nothing, null, [new UsesTable.CallArgument(value, parameter)], member, view);
        var uses = calls.SelectMany(call => call.Uses).ToArray();

        Assert.NotEmpty(uses);
        Assert.All(uses, use =>
        {
            Assert.Equal((new Place(lender), holder, action), (use.Place, use.Holder, use.Action));
            Assert.Equal(grants, OwnershipTable.HolderAllows(use.Holder, use.Action, use.Place.Path.Length));
        });
    }
}