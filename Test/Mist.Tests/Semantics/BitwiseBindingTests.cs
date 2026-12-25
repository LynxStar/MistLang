using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Generators;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class BitwiseBindingTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFittingConstantTakesTheByteTypeOnEitherSide(bool reverse)
    {
        var f = new BindingFragments();
        var type = f.Built.Type("Byte");
        var local = HandBuiltRefinements.Local(type);
        var constant = HandBuiltModel.Literal(f.Built.Type("Int32"), 15);
        var binary = Assert.IsType<BinaryExpression>(OperatorBinder.MakeBinary(HandBuiltModel.Node(), reverse ? constant : local,
            BinaryOperatorKind.BitwiseAnd, reverse ? local : constant, f.Binding, f.Builder, out _));
        Assert.Same(type, binary.Type);
        Assert.Same(type, binary.Left.Type);
        Assert.Same(type, binary.Right.Type);
    }

    [Fact]
    public void ComplementIsEvaluatedInTheContextualByteWidth()
    {
        var f = new BindingFragments();
        using var target = f.Binding.PushTargetType(f.Built.Type("Byte"));
        var syntax = BindingFragments.Expression(new BitwiseNotUnaryNode
        {
            Operand = MistAstGenerator.ExtractUnary(BindingFragments.Expression(new IntegerLiteralExpressionPrimaryNode { IntegerLiteral = BindingFragments.Token("4") })),
        });
        var result = ExpressionBinder.BindExpression(syntax, f.Binding, f.Builder);
        Assert.Same(f.Built.Type("Byte"), result.Type);
        Assert.Equal(251, IntegralConstant.Fold(result));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ABareMemberUnderABitwiseOperatorHasItsEnumsType(bool complement)
    {
        var f = new BindingFragments();
        var type = HandBuiltModel.Enum("E", f.Built.Type("Int32"));
        type.MembersList.Add(new EnumMember("X", false, null));
        f.Register(type);
        var binding = new BindingContext(new BodyScope(new TypeScope(f.Types, type)), null);
        var node = complement ? BitwiseSyntax.Not(BitwiseSyntax.Name("X")) : BitwiseSyntax.Or(BitwiseSyntax.Name("X"), BitwiseSyntax.Number(8));

        var bound = ExpressionBinder.BindExpression(BindingFragments.Expression(node), binding, f.Builder);

        var operand = bound is UnaryExpression unary ? unary.Operand : Assert.IsType<BinaryExpression>(bound).Left;
        Assert.Same(type, operand.Type);
        _ = Assert.IsType<ErrorType>(bound.Type);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void ABareMemberAloneStaysUnresolved()
    {
        var f = new BindingFragments();
        var type = HandBuiltModel.Enum("E", f.Built.Type("Int32"));
        type.MembersList.Add(new EnumMember("X", false, null));
        f.Register(type);
        var binding = new BindingContext(new BodyScope(new TypeScope(f.Types, type)), null);

        _ = Assert.IsType<UnresolvedExpression>(ExpressionBinder.BindExpression(BindingFragments.Expression(BitwiseSyntax.Name("X")), binding, f.Builder));
    }

    [Theory]
    [InlineData("integer")]
    [InlineData("boolean")]
    [InlineData("character")]
    [InlineData("string")]
    [InlineData("real")]
    public void ExactPatternsReuseConstantComparisons(string kind)
    {
        var f = new BindingFragments();
        PrimaryNode literal = kind switch
        {
            "boolean" => new TrueLiteralExpressionPrimaryNode(),
            "character" => new CharLiteralExpressionPrimaryNode { CharLiteral = BindingFragments.Token("'a'") },
            "string" => new StringLiteralExpressionPrimaryNode { StringLiteral = BindingFragments.Token("\"a\"") },
            "real" => new FloatLiteralExpressionPrimaryNode { FloatLiteral = BindingFragments.Token("1.5") },
            _ => new IntegerLiteralExpressionPrimaryNode { IntegerLiteral = BindingFragments.Token("5") },
        };
        var type = f.Built.Type(kind switch { "boolean" => "Boolean", "character" => "Char", "string" => "String", "real" => "Double", _ => "Int32" });
        _ = f.Built.Model.RegisterType(type);
        var syntax = Exact(literal);
        var bound = Assert.IsType<ComparisonPattern>(PatternBinder.Bind(syntax, type, f.Binding, f.Builder));
        Assert.Equal(ComparisonKind.Equal, bound.Kind);
        Assert.True(bound.IsExactEquality);
        Assert.Same(type, bound.Bound.Type);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void ExactEqualityIsNotATypeBound()
    {
        var f = new BindingFragments();
        var syntax = Exact(new IntegerLiteralExpressionPrimaryNode { IntegerLiteral = BindingFragments.Token("5") });
        var refined = new RefinedType(f.Built.Type("Int32"), syntax.OrPattern.Left, "Five");
        _ = PatternBinder.BindRefinement(refined, f.Binding, f.Builder);
        Assert.Equal(ParserDiagnostics.ParseError.Number, Assert.Single(f.Diagnostics.ToImmutableArray()).Number);
    }

    private static PatternNode Exact(PrimaryNode literal)
    {
        var bound = BindingFragments.Expression(literal).AsAssignment().Target;
        return new PatternNode
        {
            OrPattern = new OrPatternNode
            {
                Left = new AndPatternNode { Left = new DirectPatternUnaryPatternNode { Primary = new EqualRelationalPatternPrimaryPatternNode { Constant = BitwiseSyntax.Bound(bound) } } },
            },
        };
    }
}