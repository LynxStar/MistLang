using Mist.Generated;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

public sealed class PropertyAccessorPlanTests
{
    [Theory]
    [Trait("Tier", "1")]
    [InlineData("get => x; set { }", true, true)]
    [InlineData("get => x; init;", true, false)]
    [InlineData("get;", true, false)]
    [InlineData("set;", true, false)]
    [InlineData("get { }", false, false)]
    public void IntrinsicBodyPermissionRequiresHostPermissionAndNoAutoAccessor(string accessors, bool hostAllows, bool expected)
    {
        var node = Assert.IsType<BlockPropertyPropertyDeclarationNode>(
            ParsedSyntax.Parse($"Int32 P {{ {accessors} }}", MistParser.WithPositions.ParsePropertyDeclaration));

        Assert.Equal(expected, PropertyPlan.AdmitsBody(node, hostAllows));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false, true, false, false, false)]
    [InlineData(true, true, true, true, true)]
    [InlineData(true, false, true, false, false)]
    public void OnlyExplicitLocalConflictsWithPureAndStatic(bool stated, bool typePure, bool replaces, bool conflict, bool readOnly)
    {
        var promise = stated ? new LocalAccessorPromiseAccessorPromiseNode() : null;

        var plan = new AccessorPromisePlan(promise, true, typePure, true, false);

        Assert.Equal(replaces, plan.ReplacesOwner);
        Assert.Equal(conflict, plan.PureAndLocal);
        Assert.Equal(readOnly, plan.IsReadonly);
        Assert.Equal(stated, plan.LocalRequiresInstance);
        Assert.Equal(stated, plan.IsLocal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void DroppedAbstractInitReplacesAnEarlierSetterBeforeCheckingEmptiness()
    {
        var f = new BindingFragments();
        var host = new AbstractType("Holder", "Probe", f.Types, null, null);
        var node = ParsedSyntax.Parse("Int32 P { set; private init; } = 1;", MistParser.WithPositions.ParsePropertyDeclaration);

        new PropertyBuilder(f.Builder, f.Builder.Resolver, new AccessorBuilder(f.Builder)).Resolve(node, host);

        Assert.Equal(["MIST0314", "MIST0311"], f.Diagnostics.ToImmutableArray().Select(d => d.Number.Value));
        var property = Assert.Single(host.PropertiesList);
        Assert.Null(property.Setter);
        Assert.Null(property.Initializer);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void StaticInitReportsBeforeNarrowingAndPromiseAndPreservesBothExpressions()
    {
        var f = new BindingFragments();
        var host = new ClassType("Holder", "Probe", f.Types, null, null);
        var node = Assert.IsType<BlockPropertyPropertyDeclarationNode>(
            ParsedSyntax.Parse("static Int32 P { local public init => x; } = 1;", MistParser.WithPositions.ParsePropertyDeclaration));

        new PropertyBuilder(f.Builder, f.Builder.Resolver, new AccessorBuilder(f.Builder)).Resolve(node, host);

        Assert.Equal(["MIST0315", "MIST0310", "MIST0320"], f.Diagnostics.ToImmutableArray().Select(d => d.Number.Value));
        var property = Assert.Single(host.PropertiesList);
        Assert.Same(node.Initializer, property.Initializer!.Node);
        Assert.False(property.Setter!.IsInit);
        Assert.Same(Assert.IsType<ExpressionInitAccessorAccessorDeclarationNode>(node.Accessors[0]).Expression, property.Setter.ExpressionBody!.Node);
    }
}