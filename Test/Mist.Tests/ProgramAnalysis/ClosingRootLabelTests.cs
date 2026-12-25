using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class ClosingRootLabelTests
{
    [Fact]
    public void NestedArgumentsDoNotContributeToTheRootLabel()
    {
        var label = new ClosingRootLabels();
        var wrapper = HandBuiltModel.Class("Wrapper<>");
        _ = DeclarationFragments.Parameter(wrapper, wrapper.Scope, "T");
        var first = new ConstructedType(wrapper, [HandBuiltModel.Struct("Int32")]);
        var second = new ConstructedType(wrapper, [first]);

        Assert.Equal(label.Root(first), label.Root(second));
    }

    [Fact]
    public void AnonymousTypesShareAKindEvenWhenTheirFieldsGrow()
    {
        var label = new ClosingRootLabels();
        var first = new AnonymousType(["A"], [HandBuiltModel.Struct("Int32")]);
        var second = new AnonymousType(["A"], [first]);

        Assert.Equal(label.Root(first), label.Root(second));
    }

    [Fact]
    public void PackElementLabelsAreASetOfRootsRatherThanTheFullElements()
    {
        var label = new ClosingRootLabels();
        var integer = HandBuiltModel.Struct("Int32");
        var resource = HandBuiltModel.Class("Resource");
        resource.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        var wrapper = HandBuiltModel.Class("Tag<>");
        _ = DeclarationFragments.Parameter(wrapper, wrapper.Scope, "T");
        var first = new ConstructedType(wrapper, [integer]);
        var grown = new ConstructedType(wrapper, [first]);
        var domain = HandBuiltModel.Class("TypePack");
        var original = new LiftedType(domain, new TypePackValue([first, integer]));
        var repeated = new LiftedType(domain, new TypePackValue([integer, grown, integer, grown]));
        var different = new LiftedType(domain, new TypePackValue([integer, grown, resource]));

        Assert.Equal(label.Root(original), label.Root(repeated));
        Assert.NotEqual(label.Root(original), label.Root(different));
    }

    [Fact]
    public void PackElementsThatAreThemselvesPacksHaveOnlyTheirKindLabel()
    {
        var label = new ClosingRootLabels();
        var domain = HandBuiltModel.Class("TypePack");
        var integer = HandBuiltModel.Struct("Int32");
        var inner = new LiftedType(domain, new TypePackValue([integer]));
        var first = new LiftedType(domain, new TypePackValue([inner]));
        var second = new LiftedType(domain, new TypePackValue([first]));

        Assert.Equal(label.Root(first), label.Root(second));
    }
}