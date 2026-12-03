using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Construction.Scaffolding;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class ClosingSiteRecordingTests
{
    private readonly ProgramModelClass programModel = new();
    private readonly ClassType widget = new("Widget", "Probe", new Scope(null), null, null);
    private readonly AbstractType box = new("Box<>", "Probe", new Scope(null), null, null);
    private readonly BuilderContext context;
    private readonly ScopeResolver resolver;
    private readonly FileScope scope;

    public ClosingSiteRecordingTests()
    {
        var diagnostics = new DiagnosticBag();
        _ = programModel.AddSelfAssembly("Test");
        context = new BuilderContext(programModel, diagnostics, NullAmbientTypeProvider.Instance);
        _ = programModel.GetOrAddNamespace("Probe");
        _ = programModel.RegisterType(widget);
        _ = DeclarationFragments.Parameter(box, box.Scope, "T");
        _ = programModel.RegisterType(box);
        scope = new FileScope(context.ScopeFor(programModel.SelfAssembly!), programModel, diagnostics);
        scope.DeclareImport("Probe");
        resolver = new ScopeResolver(context);
    }

    [Fact]
    public void AConstraintBoundCarriesItsSiteAndTheParameterItBounds()
    {
        var subject = new TypeParameter("U", 0, scope, null);
        var bound = new TypeConstraintConstraintNode { Type = new TypeReferenceNode { First = Box("Widget") } };

        new ConstraintResolver(context, resolver).ResolveConstraintList(new ConstraintListNode { Constraint = bound, Constraints = [] }, subject, scope);

        var closing = Assert.Single(programModel.ConstructorConstraintClosures.Closings);
        Assert.Equal(ClosingSite.ConstraintBound, closing.Site);
        Assert.Same(subject, closing.Subject);
    }

    [Fact]
    public void OnlyTheMarkedNameCarriesTheSiteAndAnArgumentNestedInItIsAnOrdinaryUse()
    {
        var outer = Box("Widget");
        outer.TypeArgs = new TypeArgumentListNode
        {
            TypeArgument = new TypeReferenceTypeArgumentTypeArgumentNode { Type = new TypeReferenceNode { First = Box("Widget") } },
            TypeArguments = [],
        };
        programModel.ConstructorConstraintClosures.MarkSite(outer, ClosingSite.ImplementsList, widget);

        _ = resolver.Resolve(new TypeReferenceNode { First = outer }, scope);

        var sites = programModel.ConstructorConstraintClosures.Closings.ToDictionary(closing => closing.Node, closing => closing.Site);
        Assert.Equal(ClosingSite.ImplementsList, sites[outer]);
        Assert.Equal(ClosingSite.Written, Assert.Single(sites, site => !ReferenceEquals(site.Key, outer)).Value);
    }

    [Fact]
    public void AConformanceToAGenericAbstractCarriesItsSiteAndTheConformingType()
    {
        var declaration = BindingFragments.At<WithDeclarationNode>();
        declaration.TypeName = BindingFragments.Token("Widget");
        declaration.AbstractName = BindingFragments.Token("Box");
        declaration.AbstractTypeArgs = BindingFragments.TypeArguments("Widget");
        declaration.Mappings = [];
        context.PendingConformances.Add(new PendingConformance(declaration, scope, "Probe"));

        new ConformanceBuilder(context, resolver).BuildAll();

        var closing = Assert.Single(programModel.ConstructorConstraintClosures.Closings);
        Assert.Same(declaration, closing.Node);
        Assert.Equal(ClosingSite.Conformance, closing.Site);
        Assert.Same(widget, closing.Subject);
    }

    [Fact]
    public void AnUnclonedNewtypeUseRecordsItsOwnParametersClosing()
    {
        var newtype = new Newtype("Wrapped", "Probe", new Scope(null), null, BindingFragments.At<NewtypeDeclarationNode>());
        var placeholder = new TypeParameter("T", 0, newtype.Scope, newtype);
        newtype.TypeParametersList.Add(placeholder);
        var node = BindingFragments.At<NamedSingleTypeRefSingleTypeRefNode>();

        programModel.ConstructorConstraintClosures.RecordType(newtype, [widget], node);

        var closing = Assert.Single(programModel.ConstructorConstraintClosures.Closings);
        Assert.Same(placeholder, closing.Parameter);
        Assert.Same(widget, closing.Argument);
        Assert.Same(widget, closing.Closing.Apply(placeholder, interner: null));
    }

    [Theory]
    [InlineData("member")]
    [InlineData("name")]
    public void AGenericTypeNamedForAStaticRecordsEverySlotItCloses(string written)
    {
        var f = new BindingFragments();
        var gauge = new ClassType("Gauge<>", "Probe", new Scope(null), null, null);
        var slot = new TypeParameter("T", 0, gauge.Scope, gauge);
        gauge.TypeParametersList.Add(slot);
        f.Register(gauge);
        var plain = HandBuiltModel.Class("Plain");
        f.Register(plain);
        Storm.Runtime.SyntaxNode node;

        if(written == "member")
        {
            var access = BindingFragments.At<GenericTypeMemberAccessExpressionPrimaryNode>();
            access.Type = BindingFragments.Name("Gauge");
            access.TypeArgs = BindingFragments.TypeArguments("Plain");
            access.Member = BindingFragments.Token("Count");
            node = access;
            _ = GenericTypeMemberBinder.BindMemberAccess(access, f.Binding, f.Builder);
        }
        else
        {
            var name = BindingFragments.At<GenericNameExpressionPrimaryNode>();
            name.Name = BindingFragments.Token("Gauge");
            name.TypeArgs = BindingFragments.TypeArguments("Plain");
            node = name;
            _ = f.Bind(name);
        }

        var closing = Assert.Single(f.Built.Model.ConstructorConstraintClosures.Closings);
        Assert.Same(slot, closing.Parameter);
        Assert.Same(plain, closing.Argument);
        Assert.Same(node, closing.Node);
    }

    private static NamedSingleTypeRefSingleTypeRefNode Box(string argument)
    {
        return new NamedSingleTypeRefSingleTypeRefNode { Name = BindingFragments.Name("Box"), TypeArgs = BindingFragments.TypeArguments(argument) };
    }
}