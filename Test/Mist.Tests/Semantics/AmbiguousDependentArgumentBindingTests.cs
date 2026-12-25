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
            comparison.Left = BitwiseSyntax.Wrap(new AdditiveNode
            {
                Left = Operand("2").Left,
                Group0 = [new() { Operator = BindingFragments.Token("+"), Right = comparison.Left.Left.Left.Left.Left.Left }],
            });
        }

        comparison.Left.Span = new SourceSpan(0, callee.Span.End);
        comparison.Span = new SourceSpan(0, source.Contents.Length);
        comparison.Left.Origin = origin with { AmbiguousTypeArgumentSpans = [new SourceSpan(prefix.Length + 4, 5)] };
        comparison.Group0 =
        [
            new() { Operator = BindingFragments.Token("<"), Right = BitwiseSyntax.Wrap(Operand("1")) },
            new() { Operator = BindingFragments.Token(">"), Right = BitwiseSyntax.Wrap(Operand("2")) },
            new() { Operator = BindingFragments.Token(">"), Right = BitwiseSyntax.Wrap(Operand("0")) },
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
        left.Group0 = [new() { Operator = BindingFragments.Token("<"), Right = BitwiseSyntax.Wrap(Operand("1")) }];
        var right = new RelationalComparisonRelationalNode
        {
            Left = BitwiseSyntax.Wrap(Operand("2")),
            Group0 = [new() { Operator = BindingFragments.Token(">"), Right = BitwiseSyntax.Wrap(Operand("2")) }],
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASlotSplitAcrossArgumentsIsReportedWhenTheCalleeIsAMethodGroup(bool methodGroup)
    {
        var fragments = new BindingFragments();
        var integer = fragments.Built.Type("Int32");
        if(methodGroup)
        {
            var method = fragments.Function("Mixed", integer, integer);
            method.TypeParametersList.Add(new TypeParameter("N", 0, fragments.Scope, null)
            {
                IsDependent = true,
                Domain = integer,
            });
            _ = BindingFragments.Parameter(method, "T");
            fragments.Scope.DeclareLocalFunction(new LocalFunctionDeclarationNode(), method, fragments.Diagnostics);
        }
        else
        {
            _ = fragments.Local("Mixed", integer);
        }

        var source = new SourceText("slot.mist", methodGroup ? "Mixed<2 + 1, int>(1), 0" : "Mixed<2 + 1, 3>(1), 0");
        var origin = new ParsedOrigin(source);
        var callee = new IdentifierExpressionPrimaryNode
        {
            Name = BindingFragments.Token("Mixed"),
            Span = new SourceSpan(0, 5),
            Origin = origin,
        };
        var first = Assert.IsType<AssignmentFormExpressionNode>(BindingFragments.Expression(callee));
        PrimaryNode secondLeft = methodGroup
            ? new TypeLiteralExpressionPrimaryNode
            {
                TypeRef = new TypeReferenceNode
                {
                    First = new PrimitiveSingleTypeRefSingleTypeRefNode { PrimitiveType = new IntTypePrimitiveTypeNode() },
                },
                Origin = origin,
                Span = new SourceSpan(13, 3),
            }
            : new IntegerLiteralExpressionPrimaryNode { IntegerLiteral = BindingFragments.Token("3") };
        var second = Assert.IsType<AssignmentFormExpressionNode>(BindingFragments.Expression(secondLeft));
        second.Span = new SourceSpan(13, methodGroup ? 7 : 5);
        var trailing = BindingFragments.Expression(new IntegerLiteralExpressionPrimaryNode { IntegerLiteral = BindingFragments.Token("0") });
        trailing.Span = new SourceSpan(source.Contents.Length - 1, 1);
        var left = Assert.IsType<RelationalComparisonRelationalNode>(first.Assignment.Target.Left.Left.Left.Left);
        var right = Assert.IsType<RelationalComparisonRelationalNode>(second.Assignment.Target.Left.Left.Left.Left);
        right.Origin = origin;
        right.Span = second.Span;
        left.Left.Span = callee.Span;
        left.Left.Origin = origin with
        {
            AmbiguousTypeArgumentSpans = [new SourceSpan(6, 5)],
            SplitTypeArgumentListEnd = source.Contents.IndexOf('>') + 1,
        };
        var slot = Operand("2");
        slot.Group0 = [new() { Operator = BindingFragments.Token("+"), Right = Operand("1").Left }];
        left.Group0 = [new() { Operator = BindingFragments.Token("<"), Right = BitwiseSyntax.Wrap(slot) }];
        right.Group0 = [new() { Operator = BindingFragments.Token(">"), Right = BitwiseSyntax.Wrap(Operand("1")) }];

        var bound = ArgumentBinder.BindTargeted(BindingFragments.Arguments(first, second, trailing), null,
            fragments.Binding, fragments.Builder, settlesMethodGroups: true).Arguments;

        Assert.Equal(3, bound.Count);
        Assert.Same(integer, bound[2].Type);
        if(methodGroup)
        {
            _ = Assert.IsType<ErrorExpression>(bound[0]);
            _ = Assert.IsType<ErrorExpression>(bound[1]);
            var diagnostic = Assert.Single(fragments.Diagnostics.Admitted);
            Assert.Same(ParserDiagnostics.ParseError, diagnostic.Descriptor);
            Assert.Equal(ParserDiagnostics.NameDependentArgument, diagnostic.Message);
            var range = Assert.IsType<SourceRange>(diagnostic.Location);
            Assert.Same(source, range.File.Text);
            Assert.Equal(6, range.Offset);
            Assert.Equal(5, range.Length);
        }
        else
        {
            Assert.Empty(fragments.Diagnostics.Admitted);
            _ = Assert.IsType<BinaryExpression>(bound[0]);
            _ = Assert.IsType<BinaryExpression>(bound[1]);
        }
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