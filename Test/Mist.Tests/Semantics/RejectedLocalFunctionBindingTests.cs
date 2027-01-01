using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Generators;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class RejectedLocalFunctionBindingTests
{
    [Fact]
    public void TheDeclarationOwnsItsUnboundTypesAndEveryReferenceToTheRejectedSignature()
    {
        var f = new BindingFragments();
        var statement = Function("T Same<T>(T x) { T value = x; T; return value; }");
        var node = statement.LocalFunction;
        LocalFunctionBinder.Declare([statement], f.Binding, f.Builder);

        var body = Assert.IsType<LocalFunctionStatement>(LocalFunctionBinder.BindBody(node, f.Binding, f.Builder));
        var local = Assert.IsType<LocalDeclarationStatement>(body.Body.Statements[0]).Local;
        var typeValue = Assert.IsType<ExpressionStatement>(body.Body.Statements[1]).Expression;
        var genericCall = f.Bind("Same<Int32>(2)");
        var plainCall = f.Bind("Same(2)");
        var reference = f.Bind("Same");
        var stated = Assert.IsType<ExpressionStatementStatementNode>(ParsedSyntax.Statement("Same<Int32>;"));
        var statedPostfix = Assert.IsType<PostfixExpressionUnaryNode>(
            MistAstGenerator.ExtractUnary(stated.ExpressionStatement.Expression)).Primary;
        var statedReference = PostfixBinder.BindPostfix(statedPostfix, f.Binding, f.Builder);

        Assert.True(Assert.Single(body.Parameters).IsFailed);
        Assert.True(local.IsFailed);
        Assert.Same(ErrorType.Instance, local.Type);
        Assert.True(PriorFailure.Of(typeValue));
        Assert.All(new[] { genericCall, plainCall, reference, statedReference }, value =>
        {
            _ = Assert.IsType<ErrorExpression>(value);
            Assert.True(PriorFailure.Of(value));
        });
        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0370", diagnostic.Number.Value);
        Assert.Equal("fragment.mist", diagnostic.Location.Path);
        Assert.Equal(new LinePositionSpan(new LinePosition(1, 1), new LinePosition(1, 49)), diagnostic.Position());
        Assert.Empty(body.Function.TypeParametersList);
    }

    [Fact]
    public void IndependentMissingTypesAndValuesStillReportAroundARejectedSignature()
    {
        var f = new BindingFragments();
        var statement = Function("MissingReturn Same<T>(MissingParameter x) { missingBody; return x; }");
        var node = statement.LocalFunction;
        LocalFunctionBinder.Declare([statement], f.Binding, f.Builder);

        _ = LocalFunctionBinder.BindBody(node, f.Binding, f.Builder);
        var call = Assert.IsType<ErrorExpression>(f.Bind("Same<MissingArgument>(missingArgument)"));

        Assert.Equal(2, call.Children.Count);
        var diagnostics = f.Diagnostics.ToImmutableArray();
        Assert.Equal(6, diagnostics.Length);
        _ = Assert.Single(diagnostics, diagnostic => diagnostic.Number.Value == "MIST0370");
        Assert.Equal(3, diagnostics.Count(diagnostic => diagnostic.Number.Value == "MIST0298"));
        Assert.Equal(2, diagnostics.Count(diagnostic => diagnostic.Number.Value == "MIST0296"));
        Assert.Contains(diagnostics, diagnostic => diagnostic.Message.Contains("MissingArgument", StringComparison.Ordinal));
        Assert.Contains(diagnostics, diagnostic => diagnostic.Message.Contains("missingBody", StringComparison.Ordinal));
        Assert.Contains(diagnostics, diagnostic => diagnostic.Message.Contains("missingArgument", StringComparison.Ordinal));
    }

    [Fact]
    public void AnOrdinaryParameterInARejectedDeclarationStillOwnsItsIndependentRefusal()
    {
        var f = new BindingFragments();
        var statement = Function("T Same<T>(T x, Int32 number) { x(); number(); return x; }");
        var node = statement.LocalFunction;
        LocalFunctionBinder.Declare([statement], f.Binding, f.Builder);

        var body = Assert.IsType<LocalFunctionStatement>(LocalFunctionBinder.BindBody(node, f.Binding, f.Builder));

        Assert.True(body.Parameters[0].IsFailed);
        Assert.False(body.Parameters[1].IsFailed);
        Assert.Equal(new[] { "MIST0370", "MIST0363" },
            f.Diagnostics.ToImmutableArray().Select(diagnostic => diagnostic.Number.Value));
        Assert.Contains("number", f.Diagnostics.ToImmutableArray()[1].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RejectedTypeNamesStayInsideTheirDeclarationScope()
    {
        var f = new BindingFragments();
        var statement = Function("T Same<T>(T x) { }");
        var node = statement.LocalFunction;
        LocalFunctionBinder.Declare([statement], f.Binding, f.Builder);
        _ = LocalFunctionBinder.BindBody(node, f.Binding, f.Builder);

        _ = Assert.IsType<NotFoundResult>(f.Scope.Lookup(new LookupRequest("T", MemberVisibility.None, null)));
        _ = f.Bind("T");

        Assert.Equal(new[] { "MIST0370", "MIST0296" },
            f.Diagnostics.ToImmutableArray().Select(diagnostic => diagnostic.Number.Value));
    }

    [Fact]
    public void RejectedCallsStillTargetAnOrdinaryFunctionParameterAndBindItsLambdaBody()
    {
        var f = new BindingFragments();
        var statement = Function("T Same<T>(func<Int32, Int32> x) { }");
        LocalFunctionBinder.Declare([statement], f.Binding, f.Builder);

        var call = Assert.IsType<ErrorExpression>(f.Bind("Same<Int32>(x => missingLambdaValue)"));

        var argument = Assert.IsType<LambdaExpression>(call.Children[1]);
        Assert.Same(f.Built.Type("Int32"), Assert.Single(argument.Parameters).Type);
        _ = Assert.IsType<ErrorExpression>(argument.Result);
        Assert.Equal(new[] { "MIST0370", "MIST0296" },
            f.Diagnostics.ToImmutableArray().Select(diagnostic => diagnostic.Number.Value));
    }

    [Theory]
    [InlineData("new")]
    [InlineData("default")]
    [InlineData("array")]
    public void RejectedReturnAndParameterTargetsRetainTheDeclarationFailure(string shape)
    {
        var f = new BindingFragments();
        var value = shape switch
        {
            "new" => "new()",
            "default" => "default",
            _ => "[]",
        };
        var statement = Function($"T Same<T>(T x) {{ {{ return {value}; }} }}");
        var node = statement.LocalFunction;
        LocalFunctionBinder.Declare([statement], f.Binding, f.Builder);

        var body = Assert.IsType<LocalFunctionStatement>(LocalFunctionBinder.BindBody(node, f.Binding, f.Builder));
        var returned = Assert.IsType<ReturnStatement>(Assert.Single(Assert.IsType<Block>(Assert.Single(body.Body.Statements)).Statements)).Value;
        var call = Assert.IsType<ErrorExpression>(f.Bind($"Same<Int32>({value})"));

        Assert.True(PriorFailure.Of(returned!));
        Assert.True(PriorFailure.Of(call.Children[1]));
        Assert.Equal("MIST0370", Assert.Single(f.Diagnostics.ToImmutableArray()).Number.Value);
    }

    [Fact]
    public void ALocalFunctionParameterCollisionReportsTheSecondDeclarationNameSite()
    {
        var f = new BindingFragments();
        var statement = Function("""
            Int32 Same(Int32 x) {
              Int32 x = 1;
            }
            """);
        var node = statement.LocalFunction;
        LocalFunctionBinder.Declare([statement], f.Binding, f.Builder);

        _ = LocalFunctionBinder.BindBody(node, f.Binding, f.Builder);

        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0367", diagnostic.Number.Value);
        Assert.Equal("fragment.mist", diagnostic.Location.Path);
        Assert.Equal(new LinePositionSpan(new LinePosition(2, 9), new LinePosition(2, 10)), diagnostic.Position());
    }

    [Fact]
    public void AdmittedFunctionsKeepHoistingRecursionCapturesAndNestedShadowing()
    {
        var f = new BindingFragments();
        var captured = Assert.IsType<LocalReferenceExpression>(f.Local("seed", f.Built.Type("Int32"))).Local;
        var block = new Block(ParsedSyntax.Block("""
            {
                Same(2);
                Int32 Same(Int32 x) {
                    Same(2);
                    {
                        Int32 Same(Int32 x) { return seed; }
                        return Same(2);
                    }
                    return seed;
                }
            }
            """));

        BodyBinder.BindBody(block, f.Scope, null, f.Builder);

        var before = Assert.IsType<InvocationExpression>(Assert.IsType<ExpressionStatement>(block.Statements[0]).Expression);
        var function = Assert.IsType<LocalFunctionStatement>(block.Statements[1]);
        var recursive = Assert.IsType<InvocationExpression>(Assert.IsType<ExpressionStatement>(function.Body.Statements[0]).Expression);
        var nested = Assert.IsType<Block>(function.Body.Statements[1]);
        var shadow = Assert.IsType<LocalFunctionStatement>(nested.Statements[0]);
        var nestedCall = Assert.IsType<InvocationExpression>(Assert.IsType<ReturnStatement>(nested.Statements[1]).Value);
        var capture = Assert.IsType<LocalReferenceExpression>(Assert.IsType<ReturnStatement>(shadow.Body.Statements[0]).Value);

        Assert.Same(function.Function, before.Method);
        Assert.Same(function.Function, recursive.Method);
        Assert.Same(shadow.Function, nestedCall.Method);
        Assert.NotSame(function.Function, shadow.Function);
        Assert.Same(captured, capture.Local);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }


    private static LocalFunctionDeclarationStatementStatementNode Function(string text)
    {
        return Assert.IsType<LocalFunctionDeclarationStatementStatementNode>(ParsedSyntax.Statement(text));
    }
}