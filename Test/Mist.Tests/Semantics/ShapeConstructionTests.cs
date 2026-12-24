using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class ShapeConstructionTests
{
    private readonly HandBuiltModel built = new();

    [Theory]
    [InlineData("int | string", 0, true)]
    [InlineData("int | string", 1, false)]
    [InlineData("int?", 0, true)]
    [InlineData("int?", 1, true)]
    [InlineData("int?", 2, false)]
    [InlineData("string?", 0, false)]
    [InlineData("string?", 1, false)]
    [InlineData("T | string", 1, true)]
    [InlineData("(int, string)", 0, false)]
    [InlineData("(int, string)", 2, false)]
    [InlineData("(int, unresolved)", 2, true)]
    [InlineData("(int,)", 1, true)]
    [InlineData("(int,)", 2, false)]
    [InlineData("int", 1, true)]
    public void AShapeIsConstructedOnlyFromWhatItHolds(string shape, int arguments, bool expected)
    {
        IMistType integer = HandBuiltModel.Struct("Int32");
        IMistType text = built.Type("String");
        IMistType absent = built.Type("Void");
        var type = shape switch
        {
            "int | string" => built.Interner.GetOrCreateUnionType([integer, text]),
            "int?" => built.Interner.GetOrCreateUnionType([integer, absent]),
            "string?" => built.Interner.GetOrCreateUnionType([text, absent]),
            "T | string" => built.Interner.GetOrCreateUnionType([new TypeParameter("T", 0, new Scope(null), null), text]),
            "(int, string)" => new TupleType([integer, text]),
            "(int, unresolved)" => new TupleType([integer, ErrorType.Instance]),
            "(int,)" => new TupleType([integer]),
            _ => integer,
        };

        Assert.Equal(expected, ShapeConstruction.Admits(type, [.. Enumerable.Range(0, arguments).Select(_ => HandBuiltModel.Literal(integer))], built.Interner));
    }
    [Theory]
    [InlineData("byte", "2 + 3", true)]
    [InlineData("byte", "200 + 100", false)]
    [InlineData("byte", "n", false)]
    [InlineData("byte", "n + 3", false)]
    [InlineData("byte", "n switch { 5, 2 + 3 }", true)]
    [InlineData("byte", "n switch { 5, n }", false)]
    [InlineData("int", "optional int", false)]
    [InlineData("(byte, int)", "(2 + 3, n)", true)]
    [InlineData("(byte, int)", "(n, 1)", false)]
    [InlineData("converted from byte", "2 + 3", true)]
    [InlineData("converted from byte", "n", false)]
    [InlineData("converted from optional int", "optional int", true)]
    public void AnOptionalIsConstructedFromWhatCSharpConvertsToItsValue(string held, string argument, bool expected)
    {
        var integer = Number("Int32");
        var small = Number("Byte");
        var absent = built.Type("Void");
        var optional = built.Interner.GetOrCreateUnionType([integer, absent]);
        var wrapper = HandBuiltModel.Struct("Wrapper");
        if(held.StartsWith("converted", StringComparison.Ordinal))
        {
            _ = HandBuiltModel.Conversion(wrapper, held == "converted from byte" ? small : optional, wrapper);
        }

        IMistType value = held switch
        {
            "byte" => small,
            "int" => integer,
            "(byte, int)" => built.Interner.GetOrCreateTupleType([small, integer]),
            _ => wrapper,
        };
        var number = HandBuiltRefinements.Local(integer, "n");
        Expression given = argument switch
        {
            "2 + 3" => sum(literal(2), literal(3)),
            "200 + 100" => sum(literal(200), literal(100)),
            "n" => number,
            "n + 3" => sum(number, literal(3)),
            "n switch { 5, 2 + 3 }" => choice(literal(5), sum(literal(2), literal(3))),
            "n switch { 5, n }" => choice(literal(5), number),
            "(2 + 3, n)" => pair(sum(literal(2), literal(3)), number),
            "(n, 1)" => pair(number, literal(1)),
            _ => HandBuiltRefinements.Local(optional, "q"),
        };

        Assert.Equal(expected, ShapeConstruction.Admits(built.Interner.GetOrCreateUnionType([value, absent]), [given], built.Interner));

        Expression literal(int constant)
        {
            return HandBuiltModel.Literal(integer, constant);
        }

        Expression sum(Expression left, Expression right)
        {
            return new BinaryExpression(HandBuiltModel.Node(), left, BinaryOperatorKind.Add, right, integer);
        }

        Expression choice(params Expression[] results)
        {
            return new SwitchExpression(HandBuiltModel.Node(), number,
                [.. results.Select(result => new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), integer, null), null, result))], integer);
        }

        Expression pair(Expression first, Expression second)
        {
            return new TupleLiteralExpression(HandBuiltModel.Node(), [first, second], [null, null], built.Interner.GetOrCreateTupleType([integer, integer]));
        }
    }

    private static StructType Number(string name)
    {
        return new StructType(name, "Standard", new Scope(null), null, null);
    }
}