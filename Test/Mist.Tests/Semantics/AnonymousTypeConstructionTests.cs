using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class AnonymousTypeConstructionTests
{
    private static readonly ClassType Integer = new("Int32", "Standard", new Scope(null), null, null);
    private static readonly ClassType Text = new("String", "Standard", new Scope(null), null, null);

    [Fact]
    public void TheShortAndQualifiedNamesSpellEachMemberInOrder()
    {
        var inner = new AnonymousType(["S"], [Text]);
        var type = new AnonymousType(["N", "Inner"], [Integer, inner]);

        Assert.Equal("{ N: Int32, Inner: { S: String } }", type.Name);
        Assert.Equal("{ N: Standard.Int32, Inner: { S: Standard.String } }", type.FullyQualifiedName);
    }

    [Fact]
    public void EachFieldIsPublicUnrestrictedAndKeepsItsTypeReference()
    {
        var type = new AnonymousType(["B", "A"], [Text, Integer]);

        Assert.Equal(["B", "A"], type.Fields.Select(field => field.Name));
        Assert.Equal<IMistType>([Text, Integer], type.Fields.Select(field => field.Type), ReferenceEquals);
        Assert.All(type.Fields, field =>
        {
            Assert.Equal(OwnershipKind.Unrestricted, field.Ownership);
            Assert.Equal(new MemberModifiers { Accessibility = Accessibility.Public }, field.Modifiers);
        });
    }

    [Fact]
    public void TheTypeKeepsItsOwnSnapshotOfTheMembersItWasGiven()
    {
        var names = new List<string> { "N" };
        var types = new List<IMistType> { Integer };
        var type = new AnonymousType(names, types);

        names[0] = "Other";
        types.Add(Text);

        Assert.Equal(["N"], type.MemberNames);
        Assert.Same(Integer, Assert.Single(type.Fields).Type);
    }
}