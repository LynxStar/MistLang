using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class AbstractCallMemberBindingTests
{
    [Theory]
    [InlineData(false, "MIST0301")]
    [InlineData(true, "MIST0364")]
    public void FailedUseOfAnAbstractCallResultRetainsTheCallAndDefersTheDiagnostic(bool invoke, string expected)
    {
        var f = new BindingFragments();
        var owner = new AbstractType("IReader", "Probe", new Scope(null), null, null);
        var method = new Method("Read", HandBuiltModel.Class("Result"), [], default) { DeclaringType = owner };
        var node = HandBuiltModel.Node(10);
        var group = new MethodGroupExpression(node, HandBuiltModel.Literal(owner), method.Name, [method], null);
        var call = new InvocationExpression(node, group, [], method.ReturnType, method, []);

        var use = HandBuiltModel.Node(20);
        var expression = invoke
            ? PostfixBinder.BindInvocation(use, call, null, null, f.Binding, f.Builder)
            : PostfixBinder.BindMemberAccess(use, call, "Only", f.Binding, f.Builder);

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        var error = Assert.IsType<ErrorExpression>(expression);
        Assert.Same(call, Assert.Single(error.Children));
        Assert.Equal(expected, error.DeferredDiagnostic?.Number.Value);
    }
}