using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.Tests.Helpers;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class MovingTypePatternBindingTests
{
    private const string Path = "Probe/Moving.mist";

    [Theory]
    [InlineData("is")]
    [InlineData("switch")]
    public void AnOwnedTypePatternMovesItsScrutineeIntoTheVariable(string form)
    {
        var f = Fixture();

        var test = Assert.IsType<TypeTestPattern>(PatternOf(Bind(f, form, Moving("String", "s")), form));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.True(test.MovesScrutinee);
        Assert.Equal("s", test.Binding?.Name);
        Assert.Equal(OwnershipKind.Owned, test.Binding!.Ownership);
        Assert.Same(f.Built.Type("String"), test.NarrowedType);
    }

    [Theory]
    [InlineData("is")]
    [InlineData("switch")]
    public void APlainTypePatternLeavesItsScrutineeInPlace(string form)
    {
        var f = Fixture();
        var plain = At<TypePatternPrimaryPatternNode>();
        plain.Type = BindingFragments.TypeName("String");
        plain.Name = BindingFragments.Token("s");

        var test = Assert.IsType<TypeTestPattern>(PatternOf(Bind(f, form, plain), form));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.False(test.MovesScrutinee);
        Assert.Equal("s", test.Binding?.Name);
        Assert.Equal(OwnershipKind.Unrestricted, test.Binding!.Ownership);
    }

    [Theory]
    [InlineData("is", null)]
    [InlineData("is", "_")]
    [InlineData("switch", null)]
    [InlineData("switch", "_")]
    public void AnOwnedTypePatternWithNoVariableIsRefusedOnceAtThePattern(string form, string? name)
    {
        var f = Fixture();
        var moving = Moving("String", name);

        var test = Assert.IsType<TypeTestPattern>(PatternOf(Bind(f, form, moving), form));

        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0512", diagnostic.Number.Value);
        Assert.Equal(new LinePositionSpan(new LinePosition(1, 41), new LinePosition(1, 42)), diagnostic.Position());
        Assert.Null(test.Binding);
        Assert.True(test.IsFailed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ANamedTuplePatternMovesItsScrutineeAndOwnsItsBindingsOnlyWhenOwned(bool owned)
    {
        var f = Fixture();
        var type = new TypeReferenceNode
        {
            First = new TupleSingleTypeRefSingleTypeRefNode { First = Element("a", "Int32"), Rest = Element("b", "String"), TupleTypeElements = [] },
        };
        PrimaryPatternNode primary;
        if(owned)
        {
            var moving = At<MovingTypePatternPrimaryPatternNode>();
            moving.Type = type;
            moving.Name = BindingFragments.Token("t");
            primary = moving;
        }
        else
        {
            var plain = At<TypePatternPrimaryPatternNode>();
            plain.Type = type;
            plain.Name = BindingFragments.Token("t");
            primary = plain;
        }

        var tuple = Assert.IsType<TuplePattern>(PatternOf(Bind(f, "is", primary), "is"));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Equal(owned, tuple.MovesScrutinee);
        Assert.Equal(["a", "b"], tuple.Elements.Select(element => element.Binding?.Name));
        Assert.Equal("t", tuple.Binding?.Name);
        var expected = owned ? OwnershipKind.Owned : OwnershipKind.Unrestricted;
        Assert.All(tuple.Elements.Select(element => element.Binding!).Append(tuple.Binding!), binding => Assert.Equal(expected, binding.Ownership));
    }

    private static TupleTypeElementNode Element(string name, string type)
    {
        var element = At<TupleTypeElementNode>();
        element.Type = BindingFragments.TypeName(type);
        element.Name = BindingFragments.Token(name);
        return element;
    }

    private static BindingFragments Fixture()
    {
        var f = new BindingFragments();
        _ = f.Local("v", f.Built.Type("Object"));
        return f;
    }

    private static MovingTypePatternPrimaryPatternNode Moving(string type, string? name)
    {
        var moving = At<MovingTypePatternPrimaryPatternNode>();
        moving.Type = BindingFragments.TypeName(type);
        moving.Name = name is null ? null : Discardable(name);
        return moving;
    }

    private static Storm.Runtime.Token Discardable(string name)
    {
        var token = BindingFragments.Token(name);
        return name == "_"
            ? new Storm.Runtime.Token((int)TokenKind.DISCARD, token.Span, token.Start, token.End, token.Channel, token.Lexeme)
            : token;
    }

    private static Pattern PatternOf(Expression bound, string form)
    {
        return form == "is"
            ? Assert.IsType<IsPatternExpression>(bound).Pattern
            : Assert.IsType<SwitchExpression>(bound).Arms[0].Pattern;
    }

    private static Expression Bind(BindingFragments f, string form, PrimaryPatternNode primary)
    {
        var pattern = new PatternNode
        {
            OrPattern = new OrPatternNode { Left = new AndPatternNode { Left = new DirectPatternUnaryPatternNode { Primary = primary } } },
        };

        if(form == "switch")
        {
            var selection = At<SwitchExpressionSuffixPostfixSuffixNode>(60);
            selection.Arms = new SwitchArmListNode
            {
                SwitchArm = new SwitchArmNode { Pattern = pattern, Result = BindingFragments.Expression(BindingFragments.Identifier("v")) },
            };
            return f.Bind(BindingFragments.Identifier("v"), selection);
        }

        var identifier = At<IdentifierExpressionPrimaryNode>(30);
        identifier.Name = BindingFragments.Token("v");
        var expression = (AssignmentFormExpressionNode)BindingFragments.Expression(identifier);
        var relational = (RelationalComparisonRelationalNode)expression.Assignment.Target.Left.Left.Left.Left;
        expression.Assignment.Target.Left.Left.Left.Left = new IsExpressionRelationalNode { Left = relational.Left, Pattern = pattern };
        return ExpressionBinder.BindExpression(expression, f.Binding, f.Builder);
    }

    private static T At<T>(int offset = 40) where T : SyntaxNode, new()
    {
        var location = HandBuiltModel.Node(offset, Path);
        return new T { Span = location.Span, Origin = location.Origin };
    }
}