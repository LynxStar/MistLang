using Mist.Generated;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.BindingFragments;

namespace Mist.Tests.Semantics;

public sealed class ParenthesizedValueTests
{
    [Fact]
    [Trait("Tier", "1")]
    public void EveryUnionArmMustHaveAnExpressionSpelling()
    {
        var target = TypeName("x");
        target.SingleTypeRefs = [new ParenthesizedTypeRefSingleTypeRefNode { Inner = TypeName("y") }];
        Assert.True(ParenthesizedValue.CanBeValue(target));

        target.SingleTypeRefs = [new PrimitiveSingleTypeRefSingleTypeRefNode()];
        Assert.False(ParenthesizedValue.CanBeValue(target));

        target.SingleTypeRefs = [new NamedSingleTypeRefSingleTypeRefNode { Name = Name("y"), ArrayRank = new UnsizedArrayRankArrayRankSuffixNode() }];
        Assert.False(ParenthesizedValue.CanBeValue(target));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void XorKeepsTheParenthesizedUnionTogetherAndTakesTheWholeAndExpression()
    {
        var fragments = Locals();
        var target = TypeName("x");
        target.SingleTypeRefs = [TypeName("y").First];
        var node = Chain(new CastExpressionUnaryNode
        {
            TargetType = target,
            Operand = new FromEndExpressionUnaryNode { Operand = Read("z") },
        });
        node.Left.Shifts = [Chain(Read("w")).Left.Left];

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
        var target = new TypeReferenceNode { First = member("Read"), SingleTypeRefs = [member("Write")] };
        var read = new PostfixNode { Target = Identifier("P"), Suffix = [new MemberAccessSuffixPostfixSuffixNode { Name = Token("Read") }] };
        var node = Chain(new CastExpressionUnaryNode
        {
            TargetType = target,
            Operand = new FromEndExpressionUnaryNode { Operand = new PostfixExpressionUnaryNode { Primary = read } },
        });

        var xor = Assert.IsType<BinaryExpression>(OperatorBinder.BindBitwiseXor(node, fragments.Binding, fragments.Builder));

        var or = Assert.IsType<BinaryExpression>(xor.Left);
        Assert.Equal(BinaryOperatorKind.ExclusiveOr, xor.OperatorKind);
        Assert.Equal(BinaryOperatorKind.BitwiseOr, or.OperatorKind);
        Assert.Same(flags, or.Left.Type);
        Assert.Same(flags, or.Right.Type);
        Assert.Same(flags, xor.Right.Type);
        Assert.Empty(fragments.Diagnostics.ToImmutableArray());

        static NamedSingleTypeRefSingleTypeRefNode member(string name)
        {
            return new() { Name = new QualifiedIdentifierNode { IDENTIFIER = Token("P"), IDENTIFIERs = [Token(name)] } };
        }
    }

    [Fact]
    [Trait("Tier", "2")]
    public void SubtractionTakesTheProductAndAssociatesToTheLeft()
    {
        var fragments = Locals();
        var node = Chain(Minus("x", Read("y")));
        var sum = node.Left.Left.Left;
        sum.Left.Group0 = [new MultiplicativeNodeGroup0 { Operator = Token("*"), Right = new NonRangeRangeNode { Operand = Read("z") } }];
        sum.Group0 = [new AdditiveNodeGroup0 { Operator = Token("-"), Right = Chain(Read("w")).Left.Left.Left.Left }];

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
        var node = Chain(Minus("Int32", Read("x")));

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

        var target = new TypeReferenceNode
        {
            First = At<NestedGenericSingleTypeRefSingleTypeRefNode>(),
        };
        var nested = (NestedGenericSingleTypeRefSingleTypeRefNode)target.First;
        nested.Outer = Name("Outer");
        nested.OuterArgs = TypeArguments("Int32");
        nested.Nested = Name("Inner");
        nested.TypeArgs = TypeArguments("String");
        nested.Continuation = new ObjectCreationNestedNode { Name = Name(isType ? "Leaf" : "Value") };
        var unary = new CastExpressionUnaryNode
        {
            TargetType = target,
            Operand = new NegateUnaryNode { Operand = Read("x") },
        };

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
        var node = Chain(Minus("missing", Read("x")));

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
        return BitwiseSyntax.Bound(Expression(unary).AsAssignment().Target);
    }

    private static CastExpressionUnaryNode Minus(string name, UnaryNode right)
    {
        return new CastExpressionUnaryNode { TargetType = TypeName(name), Operand = new NegateUnaryNode { Operand = right } };
    }

    private static UnaryNode Read(string name)
    {
        return new PostfixExpressionUnaryNode { Primary = new PostfixNode { Target = Identifier(name) } };
    }
}