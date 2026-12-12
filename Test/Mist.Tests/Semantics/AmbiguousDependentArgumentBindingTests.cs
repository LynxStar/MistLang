using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using SourceSpan = Storm.Runtime.SourceSpan;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class AmbiguousDependentArgumentBindingTests
{
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void ComparisonWithNoValueOnTheLeftReportsTheRecoveredSlot(bool resolvesAsMethodGroup, bool withAddition)
    {
        var fragments = new BindingFragments();
        fragments.Diagnostics.Stage = PipelineStage.SemanticModelConstruction;
        if(resolvesAsMethodGroup)
        {
            var integer = fragments.Built.Type("Int32");
            var method = fragments.Function("Use", integer, integer);
            method.TypeParametersList.Add(new TypeParameter("N", 0, fragments.Scope, null)
            {
                IsDependent = true,
                Domain = integer,
            });
            fragments.Scope.DeclareLocalFunction(new LocalFunctionDeclarationNode(), method, fragments.Diagnostics);
        }

        var prefix = withAddition ? "2 + " : "";
        var source = new SourceText("slot.mist", prefix + "Use<n + 1>(2) > 0");
        var origin = new ParsedOrigin(source);
        var callee = new IdentifierExpressionPrimaryNode
        {
            Name = BindingFragments.Token("Use"),
            Span = new SourceSpan(prefix.Length, 3),
            Origin = origin,
        };
        var expression = Assert.IsType<AssignmentFormExpressionNode>(BindingFragments.Expression(callee));
        var comparison = Assert.IsType<RelationalComparisonRelationalNode>(
            expression.Assignment.Target.Left.Left.Left.Left);
        if(withAddition)
        {
            comparison.Left = new AdditiveNode
            {
                Left = Operand("2").Left,
                Group0 = [new() { Operator = BindingFragments.Token("+"), Right = comparison.Left.Left }],
            };
        }

        comparison.Left.Span = new SourceSpan(0, callee.Span.End);
        comparison.Span = new SourceSpan(0, source.Contents.Length);
        comparison.Left.Origin = origin with { AmbiguousTypeArgumentSpans = [new SourceSpan(prefix.Length + 4, 5)] };
        comparison.Group0 =
        [
            new() { Operator = BindingFragments.Token("<"), Right = Operand("1") },
            new() { Operator = BindingFragments.Token(">"), Right = Operand("2") },
            new() { Operator = BindingFragments.Token(">"), Right = Operand("0") },
        ];

        _ = Assert.IsType<ErrorExpression>(ExpressionBinder.BindExpression(expression, fragments.Binding, fragments.Builder));

        var diagnostic = Assert.Single(fragments.Diagnostics.Admitted);
        Assert.Same(ParserDiagnostics.ParseError, diagnostic.Descriptor);
        Assert.Equal(PipelineStage.SemanticModelConstruction, diagnostic.Stage);
        var location = Assert.IsType<SourceRange>(diagnostic.Location);
        Assert.Same(source, location.File.Text);
        Assert.Equal(prefix.Length + 4, location.Offset);
        Assert.Equal(5, location.Length);
    }

    [Theory]
    [InlineData("==")]
    [InlineData("||")]
    [InlineData("&&")]
    [InlineData("??")]
    [InlineData("=")]
    [InlineData("??=")]
    [InlineData("+=")]
    [InlineData("=:")]
    public void ARejectedSlotStopsBindingAcrossTheSplitComparison(string op)
    {
        var fragments = new BindingFragments();
        fragments.Diagnostics.Stage = PipelineStage.SemanticModelConstruction;
        var integer = fragments.Built.Type("Int32");
        var boolean = fragments.Built.Type("Boolean");
        var method = fragments.Function("Use", boolean, integer);
        method.TypeParametersList.Add(new TypeParameter("N", 0, fragments.Scope, null)
        {
            IsDependent = true,
            Domain = boolean,
        });
        fragments.Scope.DeclareLocalFunction(new LocalFunctionDeclarationNode(), method, fragments.Diagnostics);

        var slotText = $"1 {op} 2";
        var source = new SourceText("slot.mist", $"Use<{slotText}>(2)");
        var origin = new ParsedOrigin(source);
        var callee = new IdentifierExpressionPrimaryNode
        {
            Name = BindingFragments.Token("Use"),
            Span = new SourceSpan(0, 3),
            Origin = origin,
        };
        var expression = Assert.IsType<AssignmentFormExpressionNode>(BindingFragments.Expression(callee));
        var coalescing = expression.Assignment.Target;
        var logicalOr = coalescing.Left;
        var logicalAnd = logicalOr.Left;
        var equality = logicalAnd.Left;
        var left = Assert.IsType<RelationalComparisonRelationalNode>(equality.Left);
        left.Left.Span = callee.Span;
        left.Left.Origin = origin with { AmbiguousTypeArgumentSpans = [new SourceSpan(4, slotText.Length)] };
        left.Group0 = [new() { Operator = BindingFragments.Token("<"), Right = Operand("1") }];
        var right = new RelationalComparisonRelationalNode
        {
            Left = Operand("2"),
            Group0 = [new() { Operator = BindingFragments.Token(">"), Right = Operand("2") }],
        };
        var rightEquality = new EqualityNode { Left = right };
        var rightLogicalAnd = new LogicalAndNode { Left = rightEquality };
        switch(op)
        {
            case "==":
                equality.Group0 = [new() { Operator = BindingFragments.Token(op), Right = right }];
                break;
            case "||":
                logicalOr.LogicalAnds = [rightLogicalAnd];
                break;
            case "&&":
                logicalAnd.Equalitys = [rightEquality];
                break;
            case "??":
                coalescing.LogicalOrs = [new LogicalOrNode { Left = rightLogicalAnd }];
                break;

            default:
                var value = Assert.IsType<AssignmentFormExpressionNode>(BindingFragments.Expression(new IdentifierExpressionPrimaryNode
                {
                    Name = BindingFragments.Token("unbound"),
                    Origin = origin,
                }));
                value.Assignment.Target.Left.Left.Left = rightEquality;
                expression.Assignment.Group0 = new() { Operator = BindingFragments.Token(op), Value = value };
                break;
        }

        _ = Assert.IsType<ErrorExpression>(ExpressionBinder.BindExpression(expression, fragments.Binding, fragments.Builder));

        var diagnostic = Assert.Single(fragments.Diagnostics.Admitted);
        Assert.Same(ParserDiagnostics.ParseError, diagnostic.Descriptor);
        Assert.Equal(ParserDiagnostics.NameDependentArgument, diagnostic.Message);
        Assert.Equal(PipelineStage.SemanticModelConstruction, diagnostic.Stage);
        var location = Assert.IsType<SourceRange>(diagnostic.Location);
        Assert.Same(source, location.File.Text);
        Assert.Equal(slotText, source.Contents.Substring(location.Offset, location.Length));
    }

    private static AdditiveNode Operand(string value)
    {
        return new AdditiveNode
        {
            Left = new MultiplicativeNode
            {
                Left = new NonRangeRangeNode
                {
                    Operand = new PostfixExpressionUnaryNode
                    {
                        Primary = new PostfixNode
                        {
                            Target = new IntegerLiteralExpressionPrimaryNode { IntegerLiteral = BindingFragments.Token(value) },
                        },
                    },
                },
            },
        };
    }
}