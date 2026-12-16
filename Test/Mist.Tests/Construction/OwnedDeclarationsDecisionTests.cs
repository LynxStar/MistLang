using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

/// <summary>
/// The declared subset of the ownership-v3 glossary's Owned_Type: a class or struct written <c>owned</c>, <c>linear</c>
/// or <c>affine</c>, or a subclass of one (Requirement 1.2), and owned-fields Requirement 3.1's instance fields of one.
/// </summary>
[Trait("Tier", "1")]
public sealed class OwnedDeclarationsDecisionTests
{
    private static readonly StructType Int32 = HandBuiltModel.Struct("Int32");

    [Theory]
    [InlineData("owned", true)]
    [InlineData("linear", true)]
    [InlineData("affine", true)]
    [InlineData("ordinary", false)]
    public void AnUnmarkedTypeTakesItsStandingFromAnAncestorBeyondItsBase(string root, bool owned)
    {
        var engine = root switch
        {
            "owned" => HandBuiltModel.OwnedClass("Engine"),
            "linear" => Declared("Engine", SubstructuralDiscipline.Linear),
            "affine" => Declared("Engine", SubstructuralDiscipline.Affine),
            _ => HandBuiltModel.Class("Engine"),
        };
        var twin = HandBuiltModel.Class("TwinTurbo", HandBuiltModel.Class("Turbo", engine));

        Assert.Equal(owned, OwnedDeclarations.IsOwned(twin));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task AnOrdinaryInheritanceCycleEndsTheWalk(int length)
    {
        var members = Enumerable.Range(0, length).Select(index => HandBuiltModel.Class($"Link{index}")).ToList();
        for(var index = 0; index < length; index++)
        {
            members[index].BaseType = members[(index + 1) % length];
        }

        var judged = await Task.Run(() => OwnedDeclarations.IsOwned(members[0])).WaitAsync(TimeSpan.FromSeconds(30));

        Assert.False(judged);
    }

    [Theory]
    [InlineData("owned", false, true)]
    [InlineData("owned", true, false)]
    [InlineData("subclass-of-owned", false, true)]
    [InlineData("ordinary", false, false)]
    public void OnlyAnInstanceFieldOfAnOwnedTypeIsHeld(string declaring, bool isStatic, bool held)
    {
        var owner = declaring switch
        {
            "owned" => HandBuiltModel.OwnedClass("Vault"),
            "subclass-of-owned" => HandBuiltModel.Class("Safe", HandBuiltModel.OwnedClass("Vault")),
            _ => HandBuiltModel.Class("Vault"),
        };
        var field = new Field("Gold", Int32, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = isStatic }) { DeclaringType = owner };

        Assert.Equal(held, OwnedDeclarations.Holds(field));
    }

    private static ClassType Declared(string name, SubstructuralDiscipline discipline)
    {
        return new ClassType(name, "Probe", new Scope(null), null, null) { Modifiers = new MemberModifiers { Discipline = discipline } };
    }
}