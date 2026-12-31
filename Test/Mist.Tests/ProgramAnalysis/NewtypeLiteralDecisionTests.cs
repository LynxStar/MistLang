using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

public sealed class NewtypeLiteralDecisionTests
{
    [Trait("Tier", "1")]
    [Theory]
    [InlineData("argument", "Int32", false, "MIST0158")]
    [InlineData("operand", "Int32", false, "MIST0158")]
    [InlineData("expression lambda", "Int32", false, "MIST0158")]
    [InlineData("block lambda", "Int32", false, "MIST0158")]
    [InlineData("out of range", "Byte", true, "MIST0157")]
    public void AnUnconvertedValueCannotEnterTheNewtype(string site, string sourceName, bool outOfRange, string diagnostic)
    {
        var built = new HandBuiltModel();
        var integer = built.Type("Int32");
        var source = built.Type(sourceName);
        var clone = NewtypeFragments.Copy(HandBuiltModel.Struct("Age"), source, source, built.Interner);
        Expression value = site == "operand"
            ? new BinaryExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(integer, 30), BinaryOperatorKind.Add, HandBuiltModel.Literal(integer, 1), integer)
            : HandBuiltModel.Literal(integer, outOfRange ? 300 : 30);

        Assert.Equal(diagnostic, Assignability.Judge(value, clone, built.Interner)?.Number.Value);
    }


    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Int32", 30)]
    [InlineData("Int32", -5)]
    [InlineData("Double", 2)]
    [InlineData("String", 0)]
    public void ARecordedLiteralCopyIsAValidCast(string sourceName, int number)
    {
        var built = new HandBuiltModel();
        var source = built.Type(sourceName);
        var clone = NewtypeFragments.Copy(HandBuiltModel.Struct("LiteralCopy"), source, source, built.Interner);
        var literalType = sourceName == "String" ? source : built.Type("Int32");
        var literal = HandBuiltModel.Literal(literalType, sourceName == "String" ? "x" : Math.Abs(number), offset: 30);
        Expression operand = number < 0
            ? new UnaryExpression(literal.Node, UnaryOperatorKind.Negate, literal, literalType)
            : literal;
        var conversion = new ConversionFunction(clone.CastOperatorsList[1], source, clone);
        var cast = new CastExpression(operand.Node, operand, clone, [conversion], clone);

        Assert.Empty(built.Analyze(new CastAnalyzer(), cast));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Age", 40, 41)]
    [InlineData("Id<>", 6, 7)]
    public void RecordedLiteralCopiesAreAdmittedAtArrayElements(string name, int first, int second)
    {
        var built = new HandBuiltModel();
        var integer = built.Type("Int32");
        var clone = HandBuiltModel.Struct(name);
        if(name == "Id<>")
        {
            clone.TypeParametersList.Add(new TypeParameter("T", 0, clone.Scope, clone));
        }

        _ = NewtypeFragments.Copy(clone, integer, integer, built.Interner);
        IMistType element = name == "Id<>" ? built.Interner.GetOrCreateConstructedType(clone, [built.Type("String")]) : clone;
        var conversion = NewtypeConversionFragments.CopyInto(element, integer);
        var arrayType = built.Interner.GetOrCreateConstructedType(built.Type("Array<,>"), [element, built.Interner.LiftLiteral(integer, 2L)]);
        var elements = new[] { first, second }.Select((number, index) =>
        {
            var literal = HandBuiltModel.Literal(integer, number, offset: 30 + index * 4);
            return new CastExpression(literal.Node, literal, element, [conversion], element);
        }).ToArray();
        var array = new ArrayLiteralExpression(HandBuiltModel.Node(), element, elements, arrayType) { IsTargetTyped = true };

        Assert.Empty(built.Analyze(new AssignabilityAnalyzer(), array));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("argument", "MIST0158")]
    [InlineData("operand", "MIST0158")]
    [InlineData("expression lambda", "MIST0158")]
    [InlineData("block lambda", "MIST0158")]
    [InlineData("out of range", "MIST0157")]
    public void AValueTargetReportsAtTheUnconvertedValue(string site, string diagnosticId)
    {
        var built = new HandBuiltModel();
        var integer = built.Type("Int32");
        var tooLarge = site == "out of range";
        var source = tooLarge ? built.Type("Byte") : integer;
        var target = NewtypeFragments.Copy(HandBuiltModel.Struct("LiteralCopy"), source, source, built.Interner);
        var value = HandBuiltModel.Literal(integer, tooLarge ? 300 : 30, offset: 30);
        var signature = built.Interner.GetOrCreateFunctionType([], target);
        var take = new Method("Take", built.Type("Void"), [new Parameter("item", target)], new MemberModifiers { IsStatic = true });
        var reference = new MethodReferenceExpression(HandBuiltModel.Node(20), take);
        var binary = new BinaryExpression(value.Node, value, BinaryOperatorKind.Add, HandBuiltModel.Literal(integer, 1), integer);
        var body = site switch
        {
            "argument" => new ExpressionStatement(new InvocationExpression(reference.Node, reference, [value], take.ReturnType, take, [target])),
            "operand" => (Statement)new LocalDeclarationStatement(new LocalVariable("storage", target), binary),
            "expression lambda" => new ExpressionStatement(new LambdaExpression(HandBuiltModel.Node(), [], value, null, false, signature)),
            "block lambda" => new ExpressionStatement(new LambdaExpression(HandBuiltModel.Node(), [], null,
                HandBuiltModel.Block(new ReturnStatement(value, target)), false, signature)),
            _ => new LocalDeclarationStatement(new LocalVariable("storage", target), value),
        };

        var diagnostic = Assert.Single(built.Analyze(new AssignabilityAnalyzer(), HandBuiltModel.Block(body)));

        Assert.Equal(diagnosticId, diagnostic.Number.Value);
        Assert.Equal(30, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
    }
}