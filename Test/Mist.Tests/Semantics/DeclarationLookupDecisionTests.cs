using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.DeclarationFragments;

namespace Mist.Tests.Semantics;

public sealed class DeclarationLookupDecisionTests
{
    [Fact]
    [Trait("Tier", "2")]
    public void InstanceFieldUsesItsOwnDeclarationSite()
    {
        var fragment = new DeclarationFragments();
        var keeper = fragment.Class("Keeper");
        var field = GenericDefaultShapes.Slot(keeper, "hidden", fragment.Built.Type("Int32"));

        var slot = Assert.Single(InstanceStorage.Of(keeper));

        Assert.Same(field.DeclarationNode, slot.DeclarationNode);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void NestedTypeWithOnlyEnclosingArgumentsHasNoArrayElement()
    {
        var fragment = new DeclarationFragments();
        var keeper = fragment.Class("Keeper");
        var box = fragment.Class("Box<>", keeper, Accessibility.Private);
        _ = Parameter(box, box.Scope, "T");
        var hidden = fragment.Class("Hidden", box, Accessibility.Private);
        var enclosing = new ConstructedType(box, [fragment.Built.Type("Int32")]);

        Assert.Null(Indexability.ArrayElement(new ConstructedType(hidden, [], enclosing)));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void IntegerAccessSelectsThePrivateIndexerDeclaredByKeeper()
    {
        var binding = new BindingFragments();
        var keeper = HandBuiltModel.Class("Keeper");
        var integer = binding.Built.Type("Int32");
        var indexer = new Indexer(integer, [new Parameter("slot", integer)], Public with { Accessibility = Accessibility.Private })
        {
            DeclaringType = keeper,
            DeclarationNode = HandBuiltModel.Node(20),
            Getter = new PropertyAccessor(),
        };
        keeper.IndexersList.Add(indexer);

        var choice = Indexability.Select(Indexability.Indexers(keeper), keeper, HandBuiltModel.Literal(integer, 0), binding.Builder, binding.Binding);

        Assert.Same(indexer, choice.Selected);
        Assert.True(Indexability.Takes(choice, integer, binding.Builder));
    }
}