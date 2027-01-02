using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class CallArgumentBindingTests
{
    [Fact]
    public void TheOriginalCandidatePathClosesTheArgumentTarget()
    {
        var f = new BindingFragments();
        var ancestor = HandBuiltModel.Class("Ancestor");
        var parameter = new TypeParameter("T", 0, ancestor.Scope, ancestor);
        ancestor.TypeParametersList.Add(parameter);
        var descendant = HandBuiltModel.Class("Descendant");
        var method = BindingFragments.Member(ancestor, "Accept", f.Built.Type("Void"), parameter);
        var closed = f.Built.Interner.GetOrCreateConstructedType(ancestor, [f.Built.Type("String")]);
        var paths = new Dictionary<Method, IReadOnlyList<ConstructedType>> { [method] = [closed] };
        var syntax = ParsedSyntax.Expression("default");

        var bound = ArgumentBinder.Bind(BindingFragments.Arguments(syntax), new[] { method }, f.Binding, f.Builder,
            receiverConstructed: f.Built.Interner.GetOrCreateConstructedType(descendant, []), paths: paths);

        Assert.Same(f.Built.Type("String"), Assert.Single(bound.Arguments).Type);
        Assert.Same(syntax, Assert.Single(bound.Written));
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CandidateSpecificArgumentsPrecedeExplicitArgumentsWithoutChangingInference(bool specific)
    {
        var f = new BindingFragments();
        var owner = HandBuiltModel.Class("Api");
        var parameter = new TypeParameter("T", 0, owner.Scope, owner);
        var method = BindingFragments.Member(owner, "Accept", f.Built.Type("Void"), parameter);
        method.TypeParametersList.Add(parameter);
        var requests = 0;

        var bound = ArgumentBinder.Bind(BindingFragments.Arguments(ParsedSyntax.Expression("default")), new[] { method }, f.Binding, f.Builder,
            typeArguments: [f.Built.Type("Int32")], statedFor: candidate =>
            {
                Assert.Same(method, candidate);
                requests++;
                return specific ? [f.Built.Type("String")] : null;
            });

        Assert.Same(f.Built.Type(specific ? "String" : "Int32"), Assert.Single(bound.Arguments).Type);
        Assert.Equal(2, requests);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void DeclaredTargetFailureSuppressesASecondaryArgumentDiagnostic()
    {
        var f = new BindingFragments();
        var owner = HandBuiltModel.Class("Api");
        var method = BindingFragments.Member(owner, "Accept", f.Built.Type("Void"), ErrorType.Instance);
        method.ParametersList[0].IsFailed = true;

        var bound = ArgumentBinder.Bind(BindingFragments.Arguments(ParsedSyntax.Expression("default")), new[] { method }, f.Binding, f.Builder);

        Assert.Same(ErrorType.Instance, Assert.Single(bound.Arguments).Type);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void MissingSlotsFailOnlyUnboundShapesAndKeepTheirAnchors()
    {
        var f = new BindingFragments();
        var lambda = new UnboundLambdaExpression(Assert.IsType<LambdaFormExpressionNode>(ParsedSyntax.Expression("x => x")).Lambda);
        var contextual = new UnboundContextualExpression(ParsedSyntax.Expression("default"));
        var value = HandBuiltModel.Literal(f.Built.Type("Int32"));

        var settled = ArgumentBinder.Settle([lambda, contextual, value], CallForm.Empty, TypeSubstitution.Empty, f.Binding, f.Builder);

        Assert.Same(lambda.Node, Assert.IsType<ErrorExpression>(settled[0]).Node);
        Assert.Same(contextual.Node, Assert.IsType<ErrorExpression>(settled[1]).Node);
        Assert.Same(value, settled[2]);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }
}