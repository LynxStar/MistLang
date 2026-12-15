using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "2")]
public sealed class RefRebindBindingTests
{
    [Fact]
    public void RebindResolvesSlotsAndUsesTheirDeclaredStorageTypes()
    {
        var fragments = new BindingFragments();
        var type = fragments.Built.Type("Int32");
        var narrower = fragments.Built.Type("Int16");
        var destination = new LocalVariable("alias", type) { IsRef = true, IsReadonly = true };
        var source = new LocalVariable("storage", type);
        fragments.Scope.DeclareLocal(destination, HandBuiltModel.Node(), fragments.Diagnostics);
        fragments.Scope.DeclareLocal(source, HandBuiltModel.Node(), fragments.Diagnostics);
        fragments.Scope.Narrow(destination, narrower);
        fragments.Scope.Narrow(source, narrower);
        var node = BindingFragments.At<RefRebindStatementNode>();
        node.Name = new RefRebindNameNode { Identifier = BindingFragments.Token("alias") };
        node.Source = BindingFragments.Expression(BindingFragments.Identifier("storage"));

        var rebind = RefRebindBinder.Bind(node, fragments.Binding, fragments.Builder);

        Assert.Same(node, rebind.Node);
        Assert.Same(destination, rebind.Local);
        Assert.Same(source, Assert.IsType<LocalReferenceExpression>(rebind.Source).Local);
        Assert.Same(type, rebind.Source.Type);
        Assert.Null(BodyScope.NarrowedIn(fragments.Scope, destination));
        Assert.Empty(fragments.Diagnostics.ToImmutableArray());
    }
}