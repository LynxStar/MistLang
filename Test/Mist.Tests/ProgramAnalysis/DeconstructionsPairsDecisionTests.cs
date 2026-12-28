using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class DeconstructionsPairsDecisionTests
{
    private static readonly StructType Int = HandBuiltModel.Struct("Int32");
    private static readonly ClassType Text = HandBuiltModel.Class("Text");
    private static readonly ClassType Wide = HandBuiltModel.Class("Wide");

    [Fact]
    public void ASingleTargetIsOneWriteOfTheWholeValueEvenWhenTheValueIsATupleLiteral()
    {
        var value = Tuple(1, Number(2), Number(3));
        var target = Local("pair", value.Type);

        var pair = Assert.Single(Pairs(target, value));

        Assert.Same(target, pair.Target);
        Assert.Same(value, pair.Value);
    }

    [Fact]
    public void AMatchingLiteralPairsEachTargetWithItsOwnElement()
    {
        var (x, y, z) = (Number(11), Word(12), Number(13));
        var (a, b, c) = (Local("a", Wide), Local("b", Wide), Local("c", Wide));

        var pairs = Pairs(Tuple(100, a, b, c), Tuple(10, x, y, z));

        AssertPairs(pairs, (a, x), (b, y), (c, z));
    }

    [Fact]
    public void AnOperatorlessConversionIsSeenThroughToTheLiteralItWraps()
    {
        var (x, y) = (Number(11), Word(12));
        var literal = Tuple(10, x, y);
        var inner = new ImplicitConversionExpression(literal.Node, literal, literal.Type, []);
        var outer = new ImplicitConversionExpression(literal.Node, inner, literal.Type, []);
        var (a, b) = (Local("a", Wide), Local("b", Wide));

        var pairs = Pairs(Tuple(100, a, b), outer);

        AssertPairs(pairs, (a, x), (b, y));
    }

    [Fact]
    public void AConversionThroughADeclaredOperatorIsReadByPositionFromTheConvertedValue()
    {
        var literal = Tuple(10, Number(11), Number(12));
        var converted = new TupleType([Text, Wide]);
        var cast = HandBuiltModel.Conversion(HandBuiltModel.Class("Packer"), literal.Type, converted);
        var value = new ImplicitConversionExpression(HandBuiltModel.Node(20), literal, converted,
            [new ConversionFunction(cast, literal.Type, converted)]);
        var (a, b) = (Local("a", Wide), Local("b", Wide));

        var pairs = Pairs(Tuple(100, a, b), value);

        AssertTargets(pairs, a, b);
        AssertRead(pairs[0].Value, value, "Item1", Text);
        AssertRead(pairs[1].Value, value, "Item2", Wide);
    }

    [Fact]
    public void ALongerLiteralIsReadByPositionRatherThanPairedElementwise()
    {
        var value = Tuple(10, Number(11), Word(12), Number(13));
        var (a, b) = (Local("a", Wide), Local("b", Wide));

        var pairs = Pairs(Tuple(100, a, b), value);

        AssertTargets(pairs, a, b);
        AssertRead(pairs[0].Value, value, "Item1", Int);
        AssertRead(pairs[1].Value, value, "Item2", Text);
    }

    [Fact]
    public void AShorterLiteralIsReadByPositionAndAPositionBeyondItsTypeTakesTheTargetType()
    {
        var value = Tuple(10, Number(11), Word(12));
        var (a, b, c) = (Local("a", Wide), Local("b", Wide), Local("c", Wide));

        var pairs = Pairs(Tuple(100, a, b, c), value);

        AssertTargets(pairs, a, b, c);
        AssertRead(pairs[0].Value, value, "Item1", Int);
        AssertRead(pairs[1].Value, value, "Item2", Text);
        AssertRead(pairs[2].Value, value, "Item3", Wide);
    }

    [Fact]
    public void ANonLiteralValueIsReadByPositionWithItsElementTypes()
    {
        var value = Local("t", new TupleType([Int, Text]), 10);
        var (a, b) = (Local("a", Wide), Local("b", Wide));

        var pairs = Pairs(Tuple(100, a, b), value);

        AssertTargets(pairs, a, b);
        AssertRead(pairs[0].Value, value, "Item1", Int);
        AssertRead(pairs[1].Value, value, "Item2", Text);
    }

    [Fact]
    public void ANamedTupleValueIsReadByPositionWithItsUnderlyingElementTypes()
    {
        var value = Local("t", new NamedTupleType(new TupleType([Int, Text]), ["count", "label"]), 10);
        var (a, b) = (Local("a", Wide), Local("b", Wide));

        var pairs = Pairs(Tuple(100, a, b), value);

        AssertRead(pairs[0].Value, value, "Item1", Int);
        AssertRead(pairs[1].Value, value, "Item2", Text);
    }

    [Fact]
    public void AValueWithoutATupleTypeIsReadWithEachTargetElementsType()
    {
        var value = Local("broken", ErrorType.Instance, 10);
        var (a, b) = (Local("a", Int), Local("b", Text));

        var pairs = Pairs(Tuple(100, a, b), value);

        AssertRead(pairs[0].Value, value, "Item1", Int);
        AssertRead(pairs[1].Value, value, "Item2", Text);
    }

    [Fact]
    public void NestedTargetsPairWithNestedLiteralElementsInTargetOrder()
    {
        var (x, y, z) = (Number(11), Word(21), Number(22));
        var (a, b, c) = (Local("a", Wide), Local("b", Wide), Local("c", Wide));

        var pairs = Pairs(Tuple(100, a, Tuple(110, b, c)), Tuple(10, x, Tuple(20, y, z)));

        AssertPairs(pairs, (a, x), (b, y), (c, z));
    }

    [Fact]
    public void NestedTargetsOverANonLiteralReadThroughTheOuterPositionalRead()
    {
        var inner = new TupleType([Text, Int]);
        var value = Local("t", new TupleType([Int, inner]), 10);
        var (a, b, c) = (Local("a", Wide), Local("b", Wide), Local("c", Wide));

        var pairs = Pairs(Tuple(100, a, Tuple(110, b, c)), value);

        AssertTargets(pairs, a, b, c);
        AssertRead(pairs[0].Value, value, "Item1", Int);
        var second = Assert.IsType<MemberAccessExpression>(Assert.IsType<MemberAccessExpression>(pairs[1].Value).Receiver);
        AssertRead(second, value, "Item2", inner);
        AssertRead(pairs[1].Value, second, "Item1", Text);
        AssertRead(pairs[2].Value, second, "Item2", Int);
    }

    [Fact]
    public void ANestedTargetOverANonLiteralElementOfALiteralReadsThatElementByPosition()
    {
        var x = Number(11);
        var element = Local("p", new TupleType([Text, Int]), 20);
        var (a, b, c) = (Local("a", Wide), Local("b", Wide), Local("c", Wide));

        var pairs = Pairs(Tuple(100, a, Tuple(110, b, c)), Tuple(10, x, element));

        AssertTargets(pairs, a, b, c);
        Assert.Same(x, pairs[0].Value);
        AssertRead(pairs[1].Value, element, "Item1", Text);
        AssertRead(pairs[2].Value, element, "Item2", Int);
    }

    private static List<(Expression Target, Expression Value)> Pairs(Expression target, Expression value)
    {
        return [.. Deconstructions.Pairs(new AssignmentExpression(HandBuiltModel.Node(), target, value, target.Type))];
    }

    private static void AssertPairs(List<(Expression Target, Expression Value)> pairs, params (Expression Target, Expression Value)[] expected)
    {
        Assert.Equal(expected.Length, pairs.Count);

        for(var i = 0; i < expected.Length; i++)
        {
            Assert.Same(expected[i].Target, pairs[i].Target);
            Assert.Same(expected[i].Value, pairs[i].Value);
        }
    }

    private static void AssertTargets(List<(Expression Target, Expression Value)> pairs, params Expression[] expected)
    {
        Assert.Equal(expected.Length, pairs.Count);

        for(var i = 0; i < expected.Length; i++)
        {
            Assert.Same(expected[i], pairs[i].Target);
        }
    }

    private static void AssertRead(Expression actual, Expression receiver, string member, IMistType type)
    {
        var read = Assert.IsType<MemberAccessExpression>(actual);
        Assert.Same(receiver, read.Receiver);
        Assert.Equal(member, read.MemberName);
        Assert.Same(type, read.Type);
        Assert.Same(receiver.Node, read.Node);
    }

    private static LiteralExpression Number(int offset)
    {
        return HandBuiltModel.Literal(Int, offset, offset);
    }

    private static LiteralExpression Word(int offset)
    {
        return HandBuiltModel.Literal(Text, "word", offset);
    }

    private static LocalReferenceExpression Local(string name, IMistType type, int offset = 0)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(offset), new LocalVariable(name, type));
    }

    private static TupleLiteralExpression Tuple(int offset, params Expression[] elements)
    {
        return new TupleLiteralExpression(HandBuiltModel.Node(offset), elements, [.. elements.Select(_ => (string?)null)],
            new TupleType([.. elements.Select(element => element.Type)]));
    }
}