using Mist.Generated;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

/// <summary>
/// ownership-v3 Requirement 10.5 at the binder: a tuple literal a deconstruction takes apart where it is written is
/// marked split, through parentheses and at every nested level the target also takes apart, so its elements are never
/// owned tuple elements; a literal the target does not match element for element stays a tuple value.
/// </summary>
[Trait("Tier", "1")]
public sealed class SplitLiteralMarkingTests
{
    private readonly BindingFragments f = new();

    [Theory]
    [InlineData("bare", 2, true)]
    [InlineData("parenthesized", 2, true)]
    [InlineData("bare", 3, false)]
    public void ADeconstructionDeclarationMarksTheLiteralItTakesApart(string form, int targets, bool marked)
    {
        var literal = Tuple(Read("a"), Read("b"));

        LiteralBinder.MarkSplit(f.Binding, form == "parenthesized" ? Parenthesized(literal) : Wrap(literal), targets);

        Assert.Equal(marked, f.Binding.SplitLiterals.Contains(literal));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnAssignmentMarksEachNestedLiteralItsTargetTakesApart(bool nestedTarget)
    {
        var inner = Tuple(Read("a"), Read("b"));
        var outer = Tuple(Wrap(inner), Read("c"));
        var int32 = f.Built.Type("Int32");
        var pair = f.Built.Interner.GetOrCreateTupleType([int32, int32]);
        var first = nestedTarget ? Literal(pair, Local("x", int32), Local("y", int32)) : Local("p", pair);
        var target = Literal(f.Built.Interner.GetOrCreateTupleType([pair, int32]), first, Local("z", int32));

        LiteralBinder.MarkSplit(f.Binding, Wrap(outer), target);

        Assert.Contains(outer, f.Binding.SplitLiterals);
        Assert.Equal(nestedTarget, f.Binding.SplitLiterals.Contains(inner));
    }

    [Fact]
    public void AnAssignmentTargetLiteralIsMarkedAtEveryLevel()
    {
        var inner = Tuple(Read("x"), Read("y"));
        var outer = Tuple(Wrap(inner), Read("z"));

        LiteralBinder.MarkTargets(f.Binding, Parenthesized(outer));

        Assert.Contains(outer, f.Binding.SplitLiterals);
        Assert.Contains(inner, f.Binding.SplitLiterals);
    }

    private Expression Local(string name, IMistType type)
    {
        return f.Local(name, type);
    }

    private static TupleLiteralExpression Literal(IMistType type, params Expression[] elements)
    {
        return new TupleLiteralExpression(HandBuiltModel.Node(), elements, [.. elements.Select(_ => (string?)null)], type);
    }

    private static TupleLiteralExpressionPrimaryNode Tuple(ExpressionNode first, ExpressionNode rest)
    {
        return new TupleLiteralExpressionPrimaryNode
        {
            First = new UnnamedTupleLiteralElementTupleLiteralElementNode { Value = first },
            Rest = new UnnamedTupleLiteralElementTupleLiteralElementNode { Value = rest },
        };
    }

    private static ExpressionNode Wrap(TupleLiteralExpressionPrimaryNode literal)
    {
        return BindingFragments.Expression(literal);
    }

    private static ExpressionNode Parenthesized(TupleLiteralExpressionPrimaryNode literal)
    {
        return BindingFragments.Expression(new ParenthesizedExpressionPrimaryNode { Inner = Wrap(literal) });
    }

    private static ExpressionNode Read(string name)
    {
        return BindingFragments.Expression(BindingFragments.Identifier(name));
    }
}