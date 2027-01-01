using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class ContextualExpressionContractReceiverTests
{
    [Theory]
    [InlineData("new")]
    [InlineData("default")]
    [InlineData("array")]
    public void APrimaryWithoutSuffixesRetainsTheDeclaredTargetFailure(string shape)
    {
        var f = new BindingFragments();
        var expression = shape switch
        {
            "new" => "new()",
            "default" => "default",
            _ => "[]",
        };

        using(f.Binding.PushTargetType(ErrorType.Instance, isFailed: true))
        {
            _ = Assert.IsType<ErrorExpression>(f.BindPostfix(expression, f.Binding));
            Assert.True(f.Binding.TargetTypeIsFailed);
            Assert.Empty(f.Diagnostics.ToImmutableArray());
        }

        Assert.Null(f.Binding.TargetType);
        Assert.False(f.Binding.TargetTypeIsFailed);
    }

    [Theory]
    [InlineData("local")]
    [InlineData("return")]
    [InlineData("argument")]
    [InlineData("inferred")]
    public void AStringSwitchReceiverKeepsItsOwnTypeAtEachResultTarget(string site)
    {
        var f = Receiver();
        const string expression = """(source switch { _ => "five", _ => "six" }).Length""";
        Expression result;
        switch(site)
        {
            case "local":
                result = Assert.IsType<LocalDeclarationStatement>(StatementBinder.BindStatement(
                    ParsedSyntax.Statement($"Int32 length = {expression};"), f.Binding, f.Builder)).Initializer!;
                break;
            case "return":
                f.Binding.ReturnType = f.Built.Type("Int32");
                result = Assert.IsType<ReturnStatement>(StatementBinder.BindStatement(
                    ParsedSyntax.Statement($"return {expression};"), f.Binding, f.Builder)).Value!;
                break;
            case "argument":
                var take = f.Function("Take", f.Built.Type("Int32"), f.Built.Type("Int32"));
                f.Scope.DeclareLocalFunction(new LocalFunctionDeclarationNode(), take, f.Diagnostics);
                result = Assert.Single(Assert.IsType<InvocationExpression>(f.BindPostfix($"Take({expression})", f.Binding)).Arguments);
                break;
            default:
                result = ExpressionBinder.BindExpression(ParsedSyntax.Expression(expression), f.Binding, f.Builder);
                break;
        }

        var member = Assert.IsType<MemberAccessExpression>(result);
        Assert.Same(f.Built.Type("Int32"), member.Type);
        var receiver = Assert.IsType<SwitchExpression>(member.Receiver);
        Assert.Same(f.Built.Type("String"), receiver.Type);
        Assert.All(receiver.Arms, arm => Assert.Same(f.Built.Type("String"), arm.Result.Type));
        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Null(f.Binding.TargetType);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnIntermediateSwitchDoesNotConsumeTheFinalMemberTarget(bool parenthesized)
    {
        var f = Receiver();
        f.Binding.TargetType = f.Built.Type("Int32");

        var result = parenthesized
            ? ExpressionBinder.BindExpression(ParsedSyntax.Expression("""(source switch { _ => "five", _ => "six" }).Length"""), f.Binding, f.Builder)
            : f.BindPostfix("""source switch { _ => "five", _ => "six" }.Length""", f.Binding);

        var member = Assert.IsType<MemberAccessExpression>(result);
        Assert.Same(f.Built.Type("String"), Assert.IsType<SwitchExpression>(member.Receiver).Type);
        Assert.Same(f.Built.Type("Int32"), member.Type);
        Assert.Same(f.Built.Type("Int32"), f.Binding.TargetType);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void ADirectlyTargetedSwitchKeepsItsDeclaredTargetThroughParentheses()
    {
        var f = Receiver();
        f.Binding.TargetType = f.Built.Type("Int64");

        var result = Assert.IsType<SwitchExpression>(f.BindPostfix("(source switch { _ => 1, _ => 2 })", f.Binding));

        Assert.Same(f.Built.Type("Int64"), result.Type);
        Assert.Same(f.Built.Type("Int64"), f.Binding.TargetType);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void NestedPostfixChainsResolveEachReceiverBeforeTheOuterTarget()
    {
        var f = Receiver();
        _ = BindingFragments.Member(f.Built.Type("Int32"), "Describe", f.Built.Type("String"));
        f.Binding.TargetType = f.Built.Type("String");

        var result = Assert.IsType<InvocationExpression>(f.BindPostfix(
            """((source switch { _ => "five", _ => "six" }).Length).Describe()""", f.Binding));

        var callee = Assert.IsType<MemberAccessExpression>(result.Receiver);
        var length = Assert.IsType<MemberAccessExpression>(callee.Receiver);
        Assert.Same(f.Built.Type("Int32"), length.Type);
        Assert.Same(f.Built.Type("String"), Assert.IsType<SwitchExpression>(length.Receiver).Type);
        Assert.Same(f.Built.Type("String"), result.Type);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData("lambda")]
    [InlineData("method-group")]
    public void AParenthesizedCallableWithoutAnotherSuffixKeepsItsContextualSignature(string shape)
    {
        var f = new BindingFragments();
        var signature = f.Built.Interner.GetOrCreateFunctionType([f.Built.Type("String")], f.Built.Type("String"));
        f.Binding.TargetType = signature;
        string expression;
        if(shape == "lambda")
        {
            expression = "(x => x)";
        }
        else
        {
            var same = f.Function("Same", f.Built.Type("String"), f.Built.Type("String"));
            f.Scope.DeclareLocalFunction(new LocalFunctionDeclarationNode(), same, f.Diagnostics);
            expression = "(Same)";
        }

        var result = f.BindPostfix(expression, f.Binding);

        Assert.Same(signature, result.Type);
        if(shape == "lambda")
        {
            _ = Assert.IsType<LambdaExpression>(result);
        }
        else
        {
            _ = Assert.IsType<FunctionReferenceExpression>(result);
        }

        Assert.Same(signature, f.Binding.TargetType);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    private static BindingFragments Receiver()
    {
        var f = new BindingFragments();
        _ = f.Local("source", f.Built.Type("Int32"));
        f.Built.Type("String").PropertiesList.Add(new Property("Length", f.Built.Type("Int32"), DeclarationFragments.Public)
        {
            DeclaringType = f.Built.Type("String"),
        });
        return f;
    }
}