using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class ArgumentGrantDecisionTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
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
        var lender = f.Local("lender", ownership: written);
        var source = Ref(lender);
        var value = shape is "switch" or "coalesce" ? f.Selected(shape, source, Ref(lender)) : Converted(source, shape);

        AssertGrant(lender, value, "borrowed", grants ? Holder.Borrowed : Holder.Frozen, UseAction.Borrow, grants);
    }

    [Theory]
    [InlineData(SubstructuralDiscipline.Linear)]
    [InlineData(SubstructuralDiscipline.Affine)]
    public void AnUnwrittenNameOfADisciplinedTypeCanLendAsAnOwner(SubstructuralDiscipline discipline)
    {
        var type = f.DisciplinedValue("class", discipline);
        var lender = new LocalVariable("lender", type);
        AssertGrant(lender, Ref(lender), "borrowed", Holder.Owner, UseAction.Borrow, grants: true);
    }

    [Theory]
    [InlineData("frozen", "frozen", true)]
    [InlineData("frozen", "borrowed", false)]
    [InlineData("borrowed", "owned", false)]
    public void ADeclaredParameterHolderCanOnlyGrantItsRights(string held, string required, bool grants)
    {
        var holder = held == "frozen" ? Holder.Frozen : Holder.Borrowed;
        var action = required switch
        {
            "frozen" => UseAction.Freeze,
            "borrowed" => UseAction.Borrow,
            _ => UseAction.Move,
        };
        var parameter = UsesFragments.Taking(held, f.Token);
        var value = new LocalVariable("value", f.Token) { Parameter = parameter };

        AssertGrant(value, Ref(value), required, holder, action, grants);
    }

    private void AssertGrant(LocalVariable lender, Expression value, string required, Holder holder, UseAction action, bool grants)
    {
        var parameter = UsesFragments.Taking(required, lender.Type);
        var member = OwnedSlotFragments.Static("Lend", f.Void, parameter);
        var tiers = new BodyTiers(new CheckedBody(member, [], Holder.Owner));
        var view = new BodyView(tiers.Of, Holder.Owner, _ => null, Signatures.Empty, new([f.Token]));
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