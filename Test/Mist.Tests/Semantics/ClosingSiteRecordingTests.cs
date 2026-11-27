using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Resolution;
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

    private static NamedSingleTypeRefSingleTypeRefNode Box(string argument)
    {
        return new NamedSingleTypeRefSingleTypeRefNode { Name = BindingFragments.Name("Box"), TypeArgs = BindingFragments.TypeArguments(argument) };
    }
}