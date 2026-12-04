using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LendFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class LendSourceDecisionTests
{
    [Theory]
    [InlineData("owned local", "Owner", false, true)]
    [InlineData("borrowed parameter", "Borrowed", false, true)]
    [InlineData("frozen parameter", "Frozen", false, false)]
    [InlineData("owned field of an owned local", "Owner", true, true)]
    [InlineData("owned field of this", "Owner", true, true)]
    [InlineData("field of a borrowed parameter", "Borrowed", true, true)]
    [InlineData("field of a frozen parameter", "Frozen", true, false)]
    public void AnOwnedPlaceLendsOnlyTheAccessItsHolderCanGrant(string name, string level, bool field, bool borrowed)
    {
        var root = new Place(name);
        var source = field ? root.Field("Inner") : root;
        var holder = Enum.Parse<Holder>(level);
        var grant = new Use(source, holder, UseAction.Borrow, name);

        Assert.Equal(borrowed, OwnershipWalk.Judge(OwnershipState.Empty, grant) is null);
        Assert.Null(OwnershipWalk.Judge(OwnershipState.Empty, grant with { Action = UseAction.Freeze }));
    }

    [Theory]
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
        var view = new BodyView(_ => Holder.Owner, Holder.ReadonlyRef, _ => null, Signatures.Empty, new([box]));

        var stands = UsesTable.Operand(source, view);

        Assert.Equal(StandsAs.Temporary, stands.As);
        Assert.Equal(new Place(source), Assert.Single(stands.Places));
    }
}