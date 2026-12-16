using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class ContextualFunctionFailureBindingTests
{
    [Theory]
    [InlineData("local", true)]
    [InlineData("local", false)]
    [InlineData("field", true)]
    [InlineData("property", true)]
    [InlineData("method", true)]
    public void InvocationWithoutAResolvedSignatureUsesTheReportedReceiverFailure(string receiverKind, bool reported)
    {
        var fragments = new BindingFragments();
        var receiver = receiverKind == "local"
            ? fragments.Local("callable", ErrorType.Instance, failed: reported)
            : ExpressionBinder.BindExpression(MemberValue(fragments, receiverKind, ErrorType.Instance, reported), fragments.Binding, fragments.Builder);
        var typed = new LambdaFormExpressionNode
        {
            Lambda = BindingFragments.Lambda(BindingFragments.Expression(BindingFragments.Identifier("missing")), statedType: "Int32"),
        };
        var arguments = BindingFragments.Arguments(IdentityLambda(), typed, IdentityLambda("last"));

        var result = Assert.IsType<InvocationExpression>(PostfixBinder.BindInvocation(
            BindingFragments.At<InvocationSuffixPostfixSuffixNode>(), receiver, arguments, typeArguments: null,
            fragments.Binding, fragments.Builder));

        _ = Assert.IsType<ErrorExpression>(result.Arguments[0]);
        _ = Assert.IsType<ErrorExpression>(result.Arguments[2]);
        MistDiagnostic[] expected = reported
            ? [ProgramModelDiagnostics.UnresolvedIdentifier]
            : [ProgramModelDiagnostics.LambdaParameterNeedsAType, ProgramModelDiagnostics.UnresolvedIdentifier, ProgramModelDiagnostics.LambdaParameterNeedsAType];
        Assert.Equal(expected, fragments.Diagnostics.Admitted.Select(diagnostic => diagnostic.Descriptor));
    }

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

    [Theory]
    [InlineData("field", true)]
    [InlineData("property", true)]
    [InlineData("method", true)]
    [InlineData("method", false)]
    public void MemberCallsPreserveTheIndependentArgumentDiagnostic(string memberKind, bool reported)
    {
        var fragments = new BindingFragments();
        var integer = fragments.Built.Type("Int32");
        var function = fragments.Built.Interner.GetOrCreateFunctionType([ErrorType.Instance, integer], integer);
        var source = MemberValue(fragments, memberKind, function, reported);
        var receiver = ExpressionBinder.BindExpression(source, fragments.Binding, fragments.Builder);
        var arguments = BindingFragments.Arguments(IdentityLambda(), IdentityLambda("independent"));

        var invocation = Assert.IsType<InvocationExpression>(PostfixBinder.BindInvocation(
            BindingFragments.At<InvocationSuffixPostfixSuffixNode>(), receiver, arguments, typeArguments: null,
            fragments.Binding, fragments.Builder));

        Assert.All(invocation.Arguments, argument => Assert.IsType<ErrorExpression>(argument));
        NameValue[] expected = reported ? [new("independent")] : [new("x"), new("independent")];
        Assert.Equal(expected, InferenceDiagnosticNames(fragments));
    }

    [Theory]
    [InlineData("field", true)]
    [InlineData("method", true)]
    [InlineData("method", false)]
    public void CoalescingUsesTheRecordedMemberTypeFailure(string memberKind, bool reported)
    {
        var fragments = new BindingFragments();
        var optional = OptionalLifting.Lift(ErrorType.Instance, fragments.Built.Type("Void"), fragments.Built.Interner);
        var left = MemberValue(fragments, memberKind, optional, reported);
        var syntax = Coalesce(left, BindingFragments.Expression(new ParenthesizedExpressionPrimaryNode { Inner = IdentityLambda() }));

        var result = Assert.IsType<CoalesceExpression>(ExpressionBinder.BindExpression(syntax, fragments.Binding, fragments.Builder));

        _ = Assert.IsType<ErrorExpression>(result.Right);
        NameValue[] expected = reported ? [] : [new("x")];
        Assert.Equal(expected, InferenceDiagnosticNames(fragments));
    }

    private static ExpressionNode MemberValue(BindingFragments fragments, string kind, IMistType type, bool reported)
    {
        var owner = HandBuiltModel.Class("Holder");
        const string name = "Source";
        var modifiers = DeclarationFragments.Public;
        var token = BindingFragments.Token(name);
        _ = fragments.Local("holder", owner);
        switch(kind)
        {
            case "field":
                owner.FieldsList.Add(new Field(name, type, OwnershipKind.Unrestricted, modifiers) { DeclaringType = owner, TypeIsFailed = reported });
                break;
            case "property":
                owner.PropertiesList.Add(new Property(name, type, modifiers) { DeclaringType = owner, TypeIsFailed = reported, Getter = new() });
                break;
            case "method":
                owner.MethodsList.Add(new Method(name, type, [], modifiers) { DeclaringType = owner, Scope = owner.Scope, ReturnTypeIsFailed = reported });
                break;
        }

        PostfixSuffixNode access = kind == "method"
            ? new MethodCallSuffixPostfixSuffixNode { Name = token }
            : new MemberAccessSuffixPostfixSuffixNode { Name = token };
        return BindingFragments.Expression(BindingFragments.Identifier("holder"), access);
    }

    private static IEnumerable<NameValue> InferenceDiagnosticNames(BindingFragments fragments)
    {
        return fragments.Diagnostics.Admitted.Select(diagnostic =>
        {
            Assert.Same(ProgramModelDiagnostics.LambdaParameterNeedsAType, diagnostic.Descriptor);
            return Assert.IsType<NameValue>(Assert.Single(diagnostic.Arguments));
        });
    }

    private static ExpressionNode Coalesce(ExpressionNode left, ExpressionNode right)
    {
        left.AsAssignment().Target.LogicalOrs = [right.AsAssignment().Target.Left];
        return left;
    }

    private static LambdaFormExpressionNode IdentityLambda(string name = "x")
    {
        var lambda = BindingFragments.Lambda(BindingFragments.Expression(BindingFragments.Identifier(name)));
        ((SingleImplicitParamLambdaParameterListNode)lambda.Params).Name = BindingFragments.Token(name);
        return new LambdaFormExpressionNode { Lambda = lambda };
    }
}