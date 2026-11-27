using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class OwnedDeclarationsTests
{
    [Theory]
    [InlineData("owned")]
    [InlineData("linear")]
    [InlineData("affine")]
    [InlineData("unmarked-subclass")]
    [InlineData("subclass-of-a-constructed-owned-base")]
    [InlineData("constructed")]
    public void AnOwnedLinearAffineOrInheritingTypeIsOwned(string shape)
    {
        var engine = CloneFragments.Class("Engine", owned: true);
        var box = CloneFragments.Class("Box", owned: true);
        box.TypeParametersList.Add(new TypeParameter("T", 0, box.Scope, box));
        var closedBox = new ConstructedType(box, [engine]);

        IMistType type = shape switch
        {
            "owned" => engine,
            "linear" => CloneFragments.Class("Ticket", discipline: SubstructuralDiscipline.Linear),
            "affine" => CloneFragments.Class("Lease", discipline: SubstructuralDiscipline.Affine),
            "unmarked-subclass" => Subclass(engine),
            "subclass-of-a-constructed-owned-base" => Subclass(closedBox),
            _ => closedBox,
        };

        Assert.True(OwnedDeclarations.IsOwned(type));
    }

    [Theory]
    [InlineData("plain")]
    [InlineData("relevant")]
    [InlineData("abstract")]
    [InlineData("subclass-of-a-plain-class")]
    [InlineData("self-cycle")]
    public void AnyOtherTypeIsNot(string shape)
    {
        var plain = CloneFragments.Class("Counter");
        var cycle = CloneFragments.Class("Loop");
        cycle.BaseType = cycle;

        IMistType type = shape switch
        {
            "plain" => plain,
            "relevant" => CloneFragments.Class("Handle", discipline: SubstructuralDiscipline.Relevant),
            "abstract" => new AbstractType("IShape", "Probe", new Scope(null), null, null),
            "subclass-of-a-plain-class" => Subclass(plain),
            _ => cycle,
        };

        Assert.False(OwnedDeclarations.IsOwned(type));
    }

    private static ClassType Subclass(MistType parent)
    {
        var child = CloneFragments.Class("Turbo");
        child.BaseType = parent;
        return child;
    }
}