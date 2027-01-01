using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class OptionalLambdaBindingTests
{
    [Theory]
    [InlineData("local", "suffix", false, false)]
    [InlineData("local", "suffix", true, true)]
    [InlineData("assignment", "union", false, true)]
    [InlineData("assignment", "union", true, false)]
    [InlineData("field", "alias", false, false)]
    [InlineData("field", "alias", true, true)]
    [InlineData("return", "optional-alias", false, true)]
    [InlineData("return", "optional-alias", true, false)]
    [InlineData("argument", "suffix", false, false)]
    [InlineData("argument", "suffix", true, true)]
    public void ExistingTargetPathsBindThePresentSignature(string site, string spelling, bool block, bool pure)
    {
        var f = new OptionalLambdaFragments(spelling, pure);
        Assert.Empty(f.Binding.Diagnostics.ToImmutableArray());

        var bound = f.BindAt(site, OptionalLambdaFragments.LambdaText(block));
        Assert.Empty(f.Binding.Diagnostics.ToImmutableArray());
        var lambda = Assert.IsType<LambdaExpression>(bound);
        Assert.Same(f.Signature, lambda.Type);
        Assert.Null(lambda.UnionCarrierDelegateType);
        Assert.Equal(pure, ((IFunctionType)lambda.Type).IsPure);
        Assert.False(lambda.IsPure);
        Assert.Same(f.Binding.Built.Type("String"), Assert.Single(lambda.Parameters).Type);
        Assert.Equal(ConversionKind.Implicit, ConversionClassifier.Classify(lambda.Type, f.Target, f.Binding.Built.Interner));
        var result = block ? Assert.IsType<ReturnStatement>(Assert.Single(lambda.Body!.Statements)).Value : lambda.Result;
        Assert.Same(lambda.Parameters[0], Assert.IsType<LocalReferenceExpression>(result).Local);
        Assert.Null(f.Binding.Binding.TargetType);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PresentSignatureSuppliesTheDeclaredResultEvenWhenTheBodyProducesItsPresentValue(bool block)
    {
        var f = new OptionalLambdaFragments();
        var interner = f.Binding.Built.Interner;
        var resultType = interner.GetOrCreateUnionType([f.Binding.Built.Type("String"), f.Binding.Built.Type("Void")]);
        var signature = interner.GetOrCreateFunctionType([f.Binding.Built.Type("String")], resultType);
        f.Binding.Binding.TargetType = interner.GetOrCreateUnionType([signature, f.Binding.Built.Type("Void")]);

        var lambda = Assert.IsType<LambdaExpression>(ExpressionBinder.BindExpression(ParsedSyntax.Expression(OptionalLambdaFragments.LambdaText(block)), f.Binding.Binding, f.Binding.Builder));

        Assert.Empty(f.Binding.Diagnostics.ToImmutableArray());
        Assert.Same(signature, lambda.Type);
        Assert.Same(resultType, ((IFunctionType)lambda.Type).ReturnType);
        if(block)
        {
            Assert.Same(resultType, Assert.IsType<ReturnStatement>(Assert.Single(lambda.Body!.Statements)).TargetType);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PresentResultSignatureContextuallyTypesANestedLambda(bool block)
    {
        var f = new OptionalLambdaFragments();
        var interner = f.Binding.Built.Interner;
        var signature = interner.GetOrCreateFunctionType([f.Binding.Built.Type("String")], f.Signature);
        f.Binding.Binding.TargetType = interner.GetOrCreateUnionType([signature, f.Binding.Built.Type("Void")]);
        var syntax = ParsedSyntax.Expression(OptionalLambdaFragments.LambdaText(block, "x => x"));

        var lambda = Assert.IsType<LambdaExpression>(ExpressionBinder.BindExpression(syntax, f.Binding.Binding, f.Binding.Builder));

        Assert.Empty(f.Binding.Diagnostics.ToImmutableArray());
        Assert.Same(signature, lambda.Type);
        var result = block ? Assert.IsType<ReturnStatement>(Assert.Single(lambda.Body!.Statements)).Value : lambda.Result;
        Assert.Same(f.Signature, Assert.IsType<LambdaExpression>(result).Type);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void DirectNonoptionalTargetsRetainTheirExistingBehavior(bool block, bool pure)
    {
        var f = new OptionalLambdaFragments(pure: pure);
        f.Binding.Binding.TargetType = f.Signature;

        var lambda = Assert.IsType<LambdaExpression>(ExpressionBinder.BindExpression(ParsedSyntax.Expression(OptionalLambdaFragments.LambdaText(block)), f.Binding.Binding, f.Binding.Builder));

        Assert.Empty(f.Binding.Diagnostics.ToImmutableArray());
        Assert.Same(f.Signature, lambda.Type);
        Assert.Same(f.Binding.Built.Type("String"), Assert.Single(lambda.Parameters).Type);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnIncompatibleBodyKeepsTheResultTargetForTheExistingAssignabilityCheck(bool block)
    {
        var f = new OptionalLambdaFragments();
        f.Binding.Binding.TargetType = f.Target;
        var syntax = ParsedSyntax.Expression(OptionalLambdaFragments.LambdaText(block, "true"));

        var lambda = Assert.IsType<LambdaExpression>(ExpressionBinder.BindExpression(syntax, f.Binding.Binding, f.Binding.Builder));

        Assert.Same(f.Signature, lambda.Type);
        var result = block ? Assert.IsType<ReturnStatement>(Assert.Single(lambda.Body!.Statements)).Value : lambda.Result;
        Assert.Same(f.Binding.Built.Type("Boolean"), result!.Type);
        Assert.Same(f.Binding.Built.Type("String"), ((IFunctionType)lambda.Type).ReturnType);
        if(block)
        {
            Assert.Same(f.Binding.Built.Type("String"), Assert.IsType<ReturnStatement>(Assert.Single(lambda.Body!.Statements)).TargetType);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OptionalTargetPreservesTheArityRefusal(bool block)
    {
        var f = new OptionalLambdaFragments();
        f.Binding.Binding.TargetType = f.Target;
        var syntax = ParsedSyntax.Expression(OptionalLambdaFragments.LambdaText(block, head: "()"));

        _ = Assert.IsType<ErrorExpression>(ExpressionBinder.BindExpression(syntax, f.Binding.Binding, f.Binding.Builder));
        Assert.Equal("MIST0359", Assert.Single(f.Binding.Diagnostics.ToImmutableArray()).Number.Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LocalLambdaStillConflictsWithAPureOptionalTarget(bool block)
    {
        var f = new OptionalLambdaFragments("optional-alias", pure: true);
        Assert.Empty(f.Binding.Diagnostics.ToImmutableArray());

        var lambda = Assert.IsType<LambdaExpression>(f.BindAt("local", OptionalLambdaFragments.LambdaText(block, head: "local x")));

        Assert.True(lambda.IsLocal);
        Assert.True(((IFunctionType)lambda.Type).IsPure);
        Assert.Equal("MIST0318", Assert.Single(f.Binding.Diagnostics.ToImmutableArray()).Number.Value);
    }

    [Theory]
    [InlineData("none")]
    [InlineData("two-callables")]
    [InlineData("two-callables-and-void")]
    public void AnImplicitParameterStillNeedsAnUnambiguousContextualTarget(string shape)
    {
        var f = new OptionalLambdaFragments();
        var second = new FunctionType([f.Binding.Built.Type("Boolean")], f.Binding.Built.Type("Boolean"));
        f.Binding.Binding.TargetType = shape switch
        {
            "none" => null,
            "two-callables" => new UnionType([f.Signature, second]),
            _ => new UnionType([f.Signature, second, f.Binding.Built.Type("Void")]),
        };

        _ = Assert.IsType<ErrorExpression>(ExpressionBinder.BindExpression(ParsedSyntax.Expression("x => x"), f.Binding.Binding, f.Binding.Builder));
        Assert.Equal("MIST0360", Assert.Single(f.Binding.Diagnostics.ToImmutableArray()).Number.Value);
    }

    [Fact]
    public void UntargetedExplicitParametersStillInferTheFunctionType()
    {
        var f = new OptionalLambdaFragments();
        var syntax = ParsedSyntax.Expression("(String x) => x");

        var lambda = Assert.IsType<LambdaExpression>(ExpressionBinder.BindExpression(syntax, f.Binding.Binding, f.Binding.Builder));

        Assert.Same(f.Signature, lambda.Type);
        Assert.Empty(f.Binding.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void OptionalReceiverDoesNotAcquireAFunctionInvocationSignature()
    {
        var f = new OptionalLambdaFragments();
        _ = f.Binding.Local("transform", f.Target);

        var call = Assert.IsType<InvocationExpression>(PostfixBinder.BindPostfix(
            ParsedSyntax.Postfix("""transform("text")"""), f.Binding.Binding, f.Binding.Builder));

        Assert.Null(call.ParameterTypes);
        Assert.Same(f.Target, call.Type);
    }
}