using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class MemberTargetFailureBindingTests
{
    private readonly BindingFragments fragment = new();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void InitializerUsesRecordedTargetFailure(bool failed)
    {
        var bound = BodyBinder.BindInitializer(new UnresolvedExpression(Lambda()), ErrorType.Instance,
            fragment.Types, fragment.Builder, failed);

        _ = Assert.IsType<ErrorExpression>(bound);
        AssertInferenceErrors(failed);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void GetterUsesRecordedTargetFailure(bool failed, bool expressionBody)
    {
        var getter = expressionBody
            ? new PropertyAccessor { ExpressionBody = new UnresolvedExpression(Lambda()) }
            : new PropertyAccessor { Body = ReturningLambda() };

        BodyBinder.BindAccessors(getter, null, new(ErrorType.Instance, failed), [], false, null,
            fragment.Types, fragment.Builder);

        var bound = expressionBody ? getter.ExpressionBody : Assert.IsType<ReturnStatement>(Assert.Single(getter.Body!.Statements)).Value;
        _ = Assert.IsType<ErrorExpression>(bound);
        AssertInferenceErrors(failed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SetterValueUsesTheRecordedMemberTypeFailure(bool failed)
    {
        var syntax = Assert.IsType<AssignmentFormExpressionNode>(BindingFragments.Expression(BindingFragments.Identifier("value")));
        syntax.Assignment.Group0 = new() { Operator = BindingFragments.Token("="), Value = Lambda() };
        var setter = new PropertyAccessor { ExpressionBody = new UnresolvedExpression(syntax) };

        BodyBinder.BindAccessors(null, setter, new(ErrorType.Instance, failed), [], false, null,
            fragment.Types, fragment.Builder);

        var bound = Assert.IsType<AssignmentExpression>(setter.ExpressionBody);
        _ = Assert.IsType<ErrorExpression>(bound.Value);
        AssertInferenceErrors(failed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MethodReturnUsesRecordedTargetFailure(bool failed)
    {
        var method = new Method("Get", ErrorType.Instance, [], DeclarationFragments.Public)
        {
            Scope = fragment.Types,
            Body = ReturningLambda(),
            ReturnTypeIsFailed = failed,
        };

        BodyBinder.BindDelegate(method, fragment.Builder);

        var returned = Assert.IsType<ReturnStatement>(Assert.Single(method.Body.Statements));
        _ = Assert.IsType<ErrorExpression>(returned.Value);
        AssertInferenceErrors(failed);
    }

    private void AssertInferenceErrors(bool failed)
    {
        if(failed)
        {
            Assert.Empty(fragment.Diagnostics.Admitted);
        }
        else
        {
            Assert.Same(ProgramModelDiagnostics.LambdaParameterNeedsAType, Assert.Single(fragment.Diagnostics.Admitted).Descriptor);
        }
    }

    private static Block ReturningLambda()
    {
        return new Block(new BlockNode
        {
            Statements = [new ReturnStatementStatementNode { ReturnStatement = new ReturnStatementNode { Value = Lambda() } }],
        });
    }

    private static ExpressionNode Lambda()
    {
        return new LambdaFormExpressionNode { Lambda = BindingFragments.Lambda(BindingFragments.Expression(BindingFragments.Identifier("x"))) };
    }
}