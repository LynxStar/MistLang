using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class ArgumentGrantDecisionTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData("as", "frozen")]
    [InlineData("cast", "frozen")]
    [InlineData("implicit", "frozen")]
    [InlineData("switch", "frozen")]
    [InlineData("coalesce", "frozen")]
    [InlineData("as", "borrowed")]
    [InlineData("cast", "borrowed")]
    [InlineData("implicit", "borrowed")]
    [InlineData("switch", "borrowed")]
    [InlineData("coalesce", "borrowed")]
    public void AConvertedOrSelectedArgumentCarriesTheOriginalHolder(string shape, string written)
    {
        var lender = f.Local("lender", f.Token);
        var holder = written == "frozen" ? Holder.Frozen : Holder.Borrowed;
        var source = Ref(lender);
        var value = shape is "switch" or "coalesce" ? f.Selected(shape, source, Ref(lender)) : Converted(source, shape);
        var parameter = UsesFragments.Taking("borrowed", lender.Type);
        var member = OwnedSlotFragments.Static("Lend", f.Void, parameter);
        var view = new BodyView(_ => holder, Holder.Owner, _ => null, Signatures.Empty, new([f.Token]));

        var calls = UsesTable.CallOf(member, MemberSignature.Nothing, null, [new UsesTable.CallArgument(value, parameter)], member, view);
        var grants = calls.SelectMany(call => call.Uses).ToArray();

        Assert.NotEmpty(grants);
        Assert.All(grants, use =>
        {
            Assert.Equal(new Place(lender), use.Place);
            Assert.Equal(holder, use.Holder);
            Assert.Equal(UseAction.Borrow, use.Action);
        });
    }

    [Theory]
    [InlineData(SubstructuralDiscipline.Linear)]
    [InlineData(SubstructuralDiscipline.Affine)]
    public void AnUnwrittenNameOfADisciplinedTypeHasAnOwningPlace(SubstructuralDiscipline discipline)
    {
        var type = f.DisciplinedValue("class", discipline);
        var lender = new LocalVariable("lender", type);
        var view = new BodyView(_ => Holder.Owner, Holder.Owner, _ => null, Signatures.Empty, new([]));

        var operand = UsesTable.Operand(Ref(lender), view);

        Assert.Equal(StandsAs.Places, operand.As);
        Assert.Equal(new Place(lender), Assert.Single(operand.Places));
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
        var use = new Use(new Place(value), holder, action, new object());

        Assert.Equal(grants, OwnershipWalk.Judge(OwnershipState.Empty, use) is null);
    }
}