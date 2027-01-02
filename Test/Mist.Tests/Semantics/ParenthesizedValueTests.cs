using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed class ParenthesizedValueTests
{
    [Theory]
    [Trait("Tier", "1")]
    [InlineData("x | (y)", true)]
    [InlineData("x | int", false)]
    [InlineData("x | y[]", false)]
    [InlineData("pure X", false)]
    [InlineData("x | (y | z?)", false)]
    [InlineData("(x)[]", false)]
    [InlineData("Outer<T>.Inner<U>.Leaf[Count]", true)]
    [InlineData("Outer<T>.Inner<U>.Leaf<V>", false)]
    [InlineData("Outer<T>.Leaf[]", false)]
    public void EveryUnionArmMustHaveAnExpressionSpelling(string text, bool expected)
    {
        var target = ParsedSyntax.Parse(text, MistParser.WithPositions.ParseTypeReference);
        Assert.Equal(expected, ParenthesizedValue.CanBeValue(target));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void OrIsOutsideThePendingOperatorStack()
    {
        _ = Assert.Throws<ArgumentOutOfRangeException>(() => OperatorBinder.Precedence(BinaryOperatorKind.BitwiseOr));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("x < < y", "<<")]
    [InlineData("x > > y", ">>")]
    public void SeparatedBracketsReportAtTheShift(string text, string spelling)
    {
        var fragments = Locals();
        var node = ParsedSyntax.Parse(text, MistParser.WithPositions.ParseBitwiseXor);
        var op = Assert.Single(node.Left.Left.Group0).Operator;
        _ = OperatorBinder.BindBitwiseXor(node, fragments.Binding, fragments.Builder);

        var error = Assert.Single(fragments.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0122", error.Number.Value);
        Assert.Equal($"Write '{spelling}' with nothing between the two brackets.", error.Message);
        var location = Assert.IsType<SourceRange>(error.Location);
        Assert.Equal((op.Span.Start, op.Span.Length), (location.Offset, location.Length));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void RecoveredXorFollowsTheRangeAndPrecedesAnotherRecoveredSubtraction()
    {
        var fragments = Locals();
        var node = ParsedSyntax.Parse("x..(y) ^ (z) - w", MistParser.WithPositions.ParseBitwiseXor);

        var xor = Assert.IsType<BinaryExpression>(OperatorBinder.BindBitwiseXor(node, fragments.Binding, fragments.Builder));
        Assert.Equal(BinaryOperatorKind.ExclusiveOr, xor.OperatorKind);
        var range = Assert.IsType<RangeExpression>(xor.Left);
        Assert.NotNull(range.Start);
        Assert.NotNull(range.End);
        Assert.Equal(BinaryOperatorKind.Subtract, Assert.IsType<BinaryExpression>(xor.Right).OperatorKind);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void SyntaxOnlyRecoveryKeepsThePrefixAndQualifiedIndexAnchors()
    {
        var node = ParsedSyntax.Parse("~-(x.y[z.w] | q) ^ w", MistParser.WithPositions.ParseUnary);
        var split = Assert.IsType<ParenthesizedValue.Infix>(ParenthesizedValue.Split(node, null));
        var prefix = Assert.IsType<BitwiseNotUnaryNode>(split.Left);
        var left = Assert.IsType<PostfixExpressionUnaryNode>(Assert.IsType<NegateUnaryNode>(prefix.Operand).Operand);
        Assert.Same(node.Origin, prefix.Origin);
        Assert.Equal((node.Span.Start, left.Span.End), (prefix.Span.Start, prefix.Span.End));

        var group = Assert.IsType<ParenthesizedExpressionPrimaryNode>(left.Primary.Target);
        var chain = BitwiseSyntax.Bound(group.Inner.AsAssignment().Target);
        var unary = Assert.IsType<NonRangeRangeNode>(chain.Left.Left.Left.Left.Left).Operand;
        var suffixes = Assert.IsType<PostfixExpressionUnaryNode>(unary).Primary.Suffix;
        var member = Assert.IsType<MemberAccessSuffixPostfixSuffixNode>(suffixes[0]);
        var index = Assert.IsType<IndexSuffixPostfixSuffixNode>(suffixes[1]);
        Assert.Same(node.Origin, member.Origin);
        Assert.Same(node.Origin, index.Origin);
        Assert.Equal((5, 1), (member.Span.Start, member.Span.Length));
        Assert.Equal((6, 5), (index.Span.Start, index.Span.Length));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void XorKeepsTheParenthesizedUnionTogetherAndTakesTheWholeAndExpression()
    {
        var fragments = Locals();
        var node = ParsedSyntax.Parse("(x | y) ^ z & w", MistParser.WithPositions.ParseBitwiseXor);

        var xor = Assert.IsType<BinaryExpression>(OperatorBinder.BindBitwiseXor(node, fragments.Binding, fragments.Builder));

        Assert.Equal(BinaryOperatorKind.ExclusiveOr, xor.OperatorKind);
        Assert.Equal(BinaryOperatorKind.BitwiseOr, Assert.IsType<BinaryExpression>(xor.Left).OperatorKind);
        Assert.Equal(BinaryOperatorKind.BitwiseAnd, Assert.IsType<BinaryExpression>(xor.Right).OperatorKind);
        Assert.Empty(fragments.Diagnostics.ToImmutableArray());
    }

    [Fact]
    [Trait("Tier", "2")]
    public void FlagMembersBindAsValuesOnBothSidesOfTheParenthesizedOr()
    {
        var fragments = new BindingFragments();
        var flags = HandBuiltModel.Enum("P", fragments.Built.Type("Int32"));
        flags.IsFlags = true;
        flags.MembersList.Add(new EnumMember("Read", false, null));
        flags.MembersList.Add(new EnumMember("Write", false, null));
        fragments.Register(flags);
        var node = ParsedSyntax.Parse("(P.Read | P.Write) ^ P.Read", MistParser.WithPositions.ParseBitwiseXor);

        var xor = Assert.IsType<BinaryExpression>(OperatorBinder.BindBitwiseXor(node, fragments.Binding, fragments.Builder));

        var or = Assert.IsType<BinaryExpression>(xor.Left);
        Assert.Equal(BinaryOperatorKind.ExclusiveOr, xor.OperatorKind);
        Assert.Equal(BinaryOperatorKind.BitwiseOr, or.OperatorKind);
        Assert.Same(flags, or.Left.Type);
        Assert.Same(flags, or.Right.Type);
        Assert.Same(flags, xor.Right.Type);
        Assert.Empty(fragments.Diagnostics.ToImmutableArray());
    }

    [Fact]
    [Trait("Tier", "2")]
    public void SubtractionTakesTheProductAndAssociatesToTheLeft()
    {
        var fragments = Locals();
        var node = ParsedSyntax.Parse("(x) - y * z - w", MistParser.WithPositions.ParseBitwiseXor);

        var last = Assert.IsType<BinaryExpression>(OperatorBinder.BindBitwiseXor(node, fragments.Binding, fragments.Builder));

        var first = Assert.IsType<BinaryExpression>(last.Left);
        Assert.Equal(BinaryOperatorKind.Subtract, last.OperatorKind);
        Assert.Equal(BinaryOperatorKind.Subtract, first.OperatorKind);
        Assert.Equal(BinaryOperatorKind.Multiply, Assert.IsType<BinaryExpression>(first.Right).OperatorKind);
        Assert.Empty(fragments.Diagnostics.ToImmutableArray());
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ATypeKeepsTheNegationInsideTheCast()
    {
        var fragments = Locals();
        var node = ParsedSyntax.Parse("(Int32) -x", MistParser.WithPositions.ParseBitwiseXor);

        var cast = Assert.IsType<CastExpression>(OperatorBinder.BindBitwiseXor(node, fragments.Binding, fragments.Builder));

        _ = Assert.IsType<UnaryExpression>(cast.Operand);
        Assert.Empty(fragments.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void ALayeredQualifierDistinguishesAStaticReadFromACast(bool isType)
    {
        var fragments = Locals();
        var outer = new ClassType("Outer<>", "Probe", new Scope(null), null, null) { Modifiers = DeclarationFragments.Public };
        var inner = new ClassType("Inner<>", "Probe", new Scope(outer.Scope), outer, null) { Modifiers = DeclarationFragments.Public };
        outer.TypeParametersList.Add(new TypeParameter("T", 0, outer.Scope, outer));
        inner.TypeParametersList.Add(new TypeParameter("U", 0, inner.Scope, inner));
        outer.NestedTypes.Add(inner);
        fragments.Register(outer);
        var integer = fragments.Built.Type("Int32");
        var property = new Property("Value", integer, DeclarationFragments.Public with { IsStatic = true }) { DeclaringType = inner };
        inner.PropertiesList.Add(property);
        var leaf = new ClassType("Leaf", "Probe", new Scope(inner.Scope), inner, null) { Modifiers = DeclarationFragments.Public };
        inner.NestedTypes.Add(leaf);

        var target = isType ? "Leaf" : "Value";
        var unary = Assert.IsType<CastExpressionUnaryNode>(
            ParsedSyntax.Parse($"(Outer<Int32>.Inner<String>.{target}) -x", MistParser.WithPositions.ParseUnary));

        var split = ParenthesizedValue.Split(unary, (fragments.Binding, fragments.Builder));

        if(isType)
        {
            Assert.Null(split);
        }
        else
        {
            var subtraction = Assert.IsType<ParenthesizedValue.Infix>(split);
            Assert.Equal(BinaryOperatorKind.Subtract, subtraction.Kind);
            var bound = OperatorBinder.BindBitwiseXor(Chain(subtraction.Left), fragments.Binding, fragments.Builder);
            Assert.Same(property, Assert.IsType<PropertyResult>(Assert.IsType<MemberAccessExpression>(bound).Member).Property);
        }

        Assert.Empty(fragments.Diagnostics.ToImmutableArray());
    }

    [Fact]
    [Trait("Tier", "2")]
    public void UnknownNameReportsOnlyTheValueLookup()
    {
        var fragments = Locals();
        var node = ParsedSyntax.Parse("(missing) -x", MistParser.WithPositions.ParseBitwiseXor);

        _ = OperatorBinder.BindBitwiseXor(node, fragments.Binding, fragments.Builder);

        Assert.Equal("MIST0296", Assert.Single(fragments.Diagnostics.ToImmutableArray()).Number.Value);
    }

    private static BindingFragments Locals()
    {
        var fragments = new BindingFragments();
        foreach(var name in new[] { "x", "y", "z", "w" })
        {
            _ = fragments.Local(name, fragments.Built.Type("Int32"));
        }

        return fragments;
    }

    private static BitwiseXorNode Chain(UnaryNode unary)
    {
        return BitwiseSyntax.Bound(BindingFragments.Expression(unary).AsAssignment().Target);
    }
}