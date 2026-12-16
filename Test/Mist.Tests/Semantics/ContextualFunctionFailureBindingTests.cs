using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class ContextualFunctionFailureBindingTests
{
    [Theory]
    [InlineData("reported", 1)]
    [InlineData("unreported", 2)]
    [InlineData("valid", 1)]
    public void InvocationKeepsInferenceFailureLocalToTheArgumentSlot(string callbackState, int expectedDiagnostics)
    {
        var fragments = new BindingFragments();
        var integer = fragments.Built.Type("Int32");
        IMistType callback = callbackState == "valid"
            ? fragments.Built.Interner.GetOrCreateFunctionType([integer], integer)
            : ErrorType.Instance;
        var function = fragments.Built.Interner.GetOrCreateFunctionType([callback, integer], integer);
        var receiver = fragments.Local("callable", function, failed: callbackState == "reported");
        var arguments = BindingFragments.Arguments(IdentityLambda(), IdentityLambda());

        var result = Assert.IsType<InvocationExpression>(PostfixBinder.BindInvocation(
            BindingFragments.At<InvocationSuffixPostfixSuffixNode>(), receiver, arguments, typeArguments: null,
            fragments.Binding, fragments.Builder));

        _ = Assert.IsType<ErrorExpression>(result.Arguments[1]);
        if(callbackState == "valid")
        {
            var lambda = Assert.IsType<LambdaExpression>(result.Arguments[0]);
            Assert.Same(integer, Assert.Single(lambda.Parameters).Type);
        }
        else
        {
            _ = Assert.IsType<ErrorExpression>(result.Arguments[0]);
        }

        Assert.Equal(Enumerable.Repeat("MIST0360", expectedDiagnostics), fragments.Diagnostics.Admitted.Select(d => d.Number.Value));
    }

    [Theory]
    [InlineData("reported", false)]
    [InlineData("reported", true)]
    [InlineData("unreported", false)]
    [InlineData("valid", false)]
    public void CoalescingUsesTheFailureOfTheLeftTypeForTheFallback(string sourceState, bool chained)
    {
        var fragments = new BindingFragments();
        var interner = fragments.Built.Interner;
        var integer = fragments.Built.Type("Int32");
        var voidType = fragments.Built.Type("Void");
        IMistType function = sourceState == "valid" ? interner.GetOrCreateFunctionType([integer], integer) : ErrorType.Instance;
        _ = fragments.Local("source", OptionalLifting.Lift(function, voidType, interner), failed: sourceState == "reported");
        _ = fragments.Local("absent", voidType);
        var left = BindingFragments.Expression(BindingFragments.Identifier("source"));
        if(chained)
        {
            left = BindingFragments.Expression(new ParenthesizedExpressionPrimaryNode
            {
                Inner = Coalesce(left, BindingFragments.Expression(BindingFragments.Identifier("absent"))),
            });
        }

        var syntax = Coalesce(left, BindingFragments.Expression(new ParenthesizedExpressionPrimaryNode { Inner = IdentityLambda() }));
        var result = Assert.IsType<CoalesceExpression>(ExpressionBinder.BindExpression(syntax, fragments.Binding, fragments.Builder));

        if(sourceState == "valid")
        {
            var lambda = Assert.IsType<LambdaExpression>(result.Right);
            Assert.Same(integer, Assert.Single(lambda.Parameters).Type);
            Assert.Empty(fragments.Diagnostics.Admitted);
        }
        else
        {
            _ = Assert.IsType<ErrorExpression>(result.Right);
            string[] expected = sourceState == "reported" ? [] : ["MIST0360"];
            Assert.Equal(expected, fragments.Diagnostics.Admitted.Select(d => d.Number.Value));
        }
    }

    private static ExpressionNode Coalesce(ExpressionNode left, ExpressionNode right)
    {
        left.AsAssignment().Target.LogicalOrs = [right.AsAssignment().Target.Left];
        return left;
    }

    private static LambdaFormExpressionNode IdentityLambda()
    {
        return new LambdaFormExpressionNode
        {
            Lambda = BindingFragments.Lambda(BindingFragments.Expression(BindingFragments.Identifier("x"))),
        };
    }
}