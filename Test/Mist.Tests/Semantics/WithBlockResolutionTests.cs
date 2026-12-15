using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Construction.Scaffolding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class WithBlockResolutionTests
{
    private readonly BindingFragments fragment = new();

    [Theory]
    [InlineData(false, "Missing")]
    [InlineData(true, "Missing<>")]
    public void AnUnresolvedAbstractStopsConformance(bool generic, string unresolved)
    {
        var conformer = HandBuiltModel.Class("Logger");
        fragment.Register(conformer);
        var declaration = Block("Logger", "Missing", "GetLabel", "Name");
        if(generic)
        {
            declaration.AbstractTypeArgs = BindingFragments.TypeArguments("Int32");
        }

        Build(declaration);

        var diagnostic = Assert.Single(fragment.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0298", diagnostic.Number.Value);
        Assert.Equal($"The type '{unresolved}' could not be found.", diagnostic.Message);
        Assert.Empty(conformer.ConformancesList);
        Assert.Empty(fragment.Built.Model.ConformancesList);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AClosedClrSlotAndItsFillOfferOneMapping(bool inheritedFill)
    {
        var integer = fragment.Built.Type("Int32");
        var projected = NativeSlotFragments.Projected("Comparer<>");
        var element = DeclarationFragments.Parameter(projected, projected.Scope, "T");
        _ = NativeSlotFragments.Slot(projected, "Compare", NativeSlotKind.Required, integer, parameters: [element, element]);
        var owner = HandBuiltModel.Class("Ints", fragment.Built.Interner.GetOrCreateConstructedType(projected, [integer]));
        var fill = DeclarationFragments.Method(owner, "Compare", integer, integer, integer);
        var conformer = inheritedFill ? HandBuiltModel.Class("Derived", owner) : owner;
        fragment.Register(conformer);
        var contract = OrderContract();

        Build(Block(conformer.Name, contract.Name, "Compare", "Compare"));

        Assert.Empty(fragment.Diagnostics.ToImmutableArray());
        var conformance = Assert.Single(conformer.ConformancesList);
        var mapping = Assert.IsType<MethodMapping>(Assert.Single(conformance.Mappings));
        Assert.Same(fill, mapping.Source);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AProjectedOverrideChainOffersOneMapping(bool mistFill)
    {
        var integer = fragment.Built.Type("Int32");
        var projected = ProjectedComparerWithOverride();
        var conformer = HandBuiltModel.Class("Ints", fragment.Built.Interner.GetOrCreateConstructedType(projected, [integer]));
        var expected = mistFill
            ? DeclarationFragments.Method(conformer, "Compare", integer, integer, integer)
            : Assert.Single(projected.MethodsList);
        fragment.Register(conformer);
        var contract = OrderContract();

        Build(Block("Ints", contract.Name, "Compare", "Compare"));

        Assert.Empty(fragment.Diagnostics.ToImmutableArray());
        var conformance = Assert.Single(conformer.ConformancesList);
        var mapping = Assert.IsType<MethodMapping>(Assert.Single(conformance.Mappings));
        Assert.Same(expected, mapping.Source);
    }

    [Fact]
    public void TwoMistFillsOfOneClrSlotMapToTheNearerMember()
    {
        var integer = fragment.Built.Type("Int32");
        var projected = NativeSlotFragments.Projected("Comparer<>");
        var element = DeclarationFragments.Parameter(projected, projected.Scope, "T");
        _ = NativeSlotFragments.Slot(projected, "Compare", NativeSlotKind.Required, integer, parameters: [element, element]);
        var middle = HandBuiltModel.Class("Middle<>");
        var middleElement = DeclarationFragments.Parameter(middle, middle.Scope, "U");
        middle.BaseType = fragment.Built.Interner.GetOrCreateConstructedType(projected, [middleElement]);
        _ = DeclarationFragments.Method(middle, "Compare", integer, middleElement, middleElement);
        var conformer = HandBuiltModel.Class("Ints", fragment.Built.Interner.GetOrCreateConstructedType(middle, [integer]));
        var nearest = DeclarationFragments.Method(conformer, "Compare", integer, integer, integer);
        fragment.Register(conformer);
        var contract = OrderContract();

        Build(Block("Ints", contract.Name, "Compare", "Compare"));

        Assert.Empty(fragment.Diagnostics.ToImmutableArray());
        var conformance = Assert.Single(conformer.ConformancesList);
        var mapping = Assert.IsType<MethodMapping>(Assert.Single(conformance.Mappings));
        Assert.Same(nearest, mapping.Source);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DistinctOverloadsThatMatchAfterClosingAreStillAmbiguous(bool projectedOverride)
    {
        var integer = fragment.Built.Type("Int32");
        ClassType methods;
        if(projectedOverride)
        {
            methods = ProjectedComparerWithOverride(includeOverload: true);
        }
        else
        {
            methods = HandBuiltModel.Class("Methods<>");
            var element = DeclarationFragments.Parameter(methods, methods.Scope, "T");
            _ = BindingFragments.Member(methods, "Compare", integer, element, element);
            _ = BindingFragments.Member(methods, "Compare", integer, integer, integer);
        }

        var conformer = HandBuiltModel.Class("Ints", fragment.Built.Interner.GetOrCreateConstructedType(methods, [integer]));
        fragment.Register(conformer);
        var contract = OrderContract();

        Build(Block("Ints", contract.Name, "Compare", "Compare"));

        Assert.Equal("MIST0402", Assert.Single(fragment.Diagnostics.ToImmutableArray()).Number.Value);
        var conformance = Assert.Single(conformer.ConformancesList);
        Assert.Empty(conformance.Mappings);
        Assert.Equal(["Compare"], conformance.UnresolvedTargets);
    }

    private ClassType ProjectedComparerWithOverride(bool includeOverload = false)
    {
        var integer = fragment.Built.Type("Int32");
        var projected = NativeSlotFragments.Projected("Comparer<>");
        var element = DeclarationFragments.Parameter(projected, projected.Scope, "T");
        _ = NativeSlotFragments.Slot(projected, "Compare", NativeSlotKind.Required, integer, parameters: [element, element]);
        if(includeOverload)
        {
            _ = NativeSlotFragments.Slot(projected, "Compare", NativeSlotKind.Defaulted, integer, parameters: [integer, integer]);
        }

        var middle = NativeSlotFragments.Projected("Middle<>");
        var middleElement = DeclarationFragments.Parameter(middle, middle.Scope, "U");
        middle.BaseType = fragment.Built.Interner.GetOrCreateConstructedType(projected, [middleElement]);
        _ = NativeSlotFragments.Slot(middle, "Compare", NativeSlotKind.Defaulted, integer, parameters: [middleElement, middleElement]);
        return middle;
    }

    private AbstractType OrderContract()
    {
        var integer = fragment.Built.Type("Int32");
        var contract = new AbstractType("IOrder", "Probe", fragment.Types, null, null);
        _ = BindingFragments.Member(contract, "Compare", integer, integer, integer);
        fragment.Register(contract);
        return contract;
    }

    private void Build(WithDeclarationNode declaration)
    {
        fragment.Builder.PendingConformances.Add(new PendingConformance(declaration, fragment.Types, "Probe"));
        new ConformanceBuilder(fragment.Builder, fragment.Builder.Resolver).BuildAll();
    }

    private static WithDeclarationNode Block(string type, string contract, string source, string target)
    {
        var declaration = BindingFragments.At<WithDeclarationNode>();
        declaration.TypeName = BindingFragments.Token(type);
        declaration.AbstractName = BindingFragments.Token(contract);
        declaration.Mappings =
        [
            new MemberMappingNode
            {
                SourceName = BindingFragments.Token(source),
                TargetName = BindingFragments.Token(target),
            },
        ];
        return declaration;
    }
}