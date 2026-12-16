using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class AliasConstructorClosingTests
{
    [Theory]
    [InlineData("unconstrained")]
    [InlineData("constrained")]
    [InlineData("nested")]
    public void AliasArgumentsAreCheckedAndTheExpandedTargetSuppliesTheWitnessSignature(string target)
    {
        var integer = HandBuiltModel.Struct("Int32");
        var widget = HandBuiltModel.Class("Widget");
        var alias = new TypeAlias("Alias<>", "Probe", new Scope(null), null, new TypeAliasDeclarationNode());
        var aliasItem = DeclarationFragments.Parameter(alias, alias.Scope, "T");
        aliasItem.ConstraintsList.Add(new ConstructorConstraint([integer]));

        var product = HandBuiltModel.Struct("Product<,>");
        var productItem = DeclarationFragments.Parameter(product, product.Scope, "T");
        var constructorArgument = DeclarationFragments.Parameter(product, product.Scope, "U");
        if(target != "unconstrained")
        {
            productItem.ConstraintsList.Add(new ConstructorConstraint([constructorArgument]));
        }

        IMistType expanded = new ConstructedType(product, [aliasItem, integer]);
        alias.AliasedType = target == "nested" ? new TupleType([integer, expanded]) : expanded;
        var node = HandBuiltModel.Node();
        var registry = new ConstraintClosureRegistry();

        registry.RecordType(alias, [widget], node);

        var argumentClosing = Assert.Single(registry.Closings);
        Assert.Same(aliasItem, argumentClosing.Parameter);
        Assert.Same(widget, argumentClosing.Argument);
        Assert.Same(node, argumentClosing.Node);
        if(target == "unconstrained")
        {
            Assert.Empty(registry.Closures);
        }
        else
        {
            var witness = Assert.Single(registry.Closures);
            Assert.Same(widget, witness.TypeArgument);
            Assert.Same(constructorArgument, Assert.Single(witness.Signature));
            Assert.Same(integer, Assert.Single(witness.Closed));
        }
    }
}