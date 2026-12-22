using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.BindingFragments;
using static Mist.Tests.Helpers.FlagsFragments;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class FlagsLiteralBindingTests
{
    private readonly FlagsFragments f = new();

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public void WhereTheEnumIsExpectedALiteralIsOneValueOfIt(int count)
    {
        var literal = Assert.IsType<FlagsLiteralExpression>(f.Bind(Literal([.. Enumerable.Repeat(Local("read"), count)]), f.Access));

        Assert.Same(f.Access, literal.Type);
        Assert.Equal(count, literal.Elements.Count);
        Assert.Empty(f.Errors);
    }

    [Fact]
    public void ElementsKeepTheOrderTheyAreWrittenInAndANestedLiteralIsOneOfThem()
    {
        var bound = f.Bind(Literal(Local("write"), Literal(Local("read"), Literal()), Local("read")), f.Access);

        var elements = Assert.IsType<FlagsLiteralExpression>(bound).Elements;
        Assert.Equal("write", LocalName(elements[0]));
        var nested = Assert.IsType<FlagsLiteralExpression>(elements[1]);
        Assert.Equal("read", LocalName(nested.Elements[0]));
        Assert.Empty(Assert.IsType<FlagsLiteralExpression>(nested.Elements[1]).Elements);
        Assert.Equal("read", LocalName(elements[2]));
        Assert.Empty(f.Errors);
    }

    [Fact]
    public void AnOptionalTakesTheCombinationAsItsValue()
    {
        var bound = f.Bind(Parenthesized(Literal(Local("read"))), f.Optional(f.Access));

        Assert.Same(f.Access, bound.Type);
        Assert.Empty(f.Errors);
    }

    [Theory]
    [InlineData("none")]
    [InlineData("array")]
    [InlineData("unknown")]
    [InlineData("type parameter")]
    [InlineData("union with an array")]
    public void WhereAnArrayIsPossibleALiteralStaysOne(string expected)
    {
        var target = expected switch
        {
            "none" => null,
            "array" => f.Array(f.Access),
            "unknown" => UnknownType.Instance,
            "type parameter" => new TypeParameter("T", 0, new Scope(null), null),
            _ => f.Union(f.Access, f.Array(f.Access)),
        };

        var literal = Assert.IsType<ArrayLiteralExpression>(f.Bind(Literal(Local("read"), Local("write")), target));

        Assert.Same(f.Access, literal.ElementType);
        Assert.Empty(f.Errors);
    }

    [Fact]
    public void TheElementsOfAnArrayOfTheEnumAreValuesOfIt()
    {
        var array = Assert.IsType<ArrayLiteralExpression>(f.Bind(Literal(Literal(Local("read")), Local("write"), Literal()), f.Array(f.Access)));

        Assert.All(array.Elements, element => Assert.Same(f.Access, element.Type));
        _ = Assert.IsType<FlagsLiteralExpression>(array.Elements[0]);
        _ = Assert.IsType<FlagsLiteralExpression>(array.Elements[2]);
        Assert.Empty(f.Errors);
    }

    [Fact]
    public void ALiteralThatIsReadThroughIsAnArrayWhateverTheResultIsFor()
    {
        var read = Assert.IsType<IndexExpression>(f.Bind(Expression(LiteralPrimary(Local("read"), Local("write")), Index(Position())), f.Access));

        _ = Assert.IsType<ArrayLiteralExpression>(read.Receiver);
        Assert.Same(f.Access, read.Type);
    }

    [Fact]
    public void ALiteralInsideAnIndexIsWhatTheIndexerTakesWhateverTheResultIsFor()
    {
        var lookup = HandBuiltModel.Class("Lookup");
        lookup.IndexersList.Add(new Indexer(f.Access, [new Parameter("wanted", f.Array(f.Access))], DeclarationFragments.Public)
        {
            DeclaringType = lookup,
            Getter = new PropertyAccessor(),
        });
        _ = f.Fragments.Local("lookup", lookup);

        var read = Assert.IsType<IndexExpression>(f.Bind(Local("lookup", Index(Literal(Local("read")))), f.Access));

        _ = Assert.IsType<ArrayLiteralExpression>(read.Index);
        Assert.Empty(f.Errors);
    }

    [Fact]
    public void ALiteralInsideAnIndexIsAValueOfTheEnumWhereTheIndexerTakesOne()
    {
        var lookup = HandBuiltModel.Class("Lookup");
        lookup.IndexersList.Add(new Indexer(f.Integer, [new Parameter("wanted", f.Access)], DeclarationFragments.Public)
        {
            DeclaringType = lookup,
            Getter = new PropertyAccessor(),
        });
        _ = f.Fragments.Local("lookup", lookup);

        var read = Assert.IsType<IndexExpression>(f.Bind(Local("lookup", Index(Literal(Local("read"))))));

        _ = Assert.IsType<FlagsLiteralExpression>(read.Index);
        Assert.Empty(f.Errors);
    }

    [Theory]
    [InlineData("==")]
    [InlineData("!=")]
    public void AComparisonOfTwoLiteralsComparesArraysWhateverItsResultIsFor(string written)
    {
        var comparison = Assert.IsType<BinaryExpression>(
            f.Bind(Equality(Literal(Local("read")), Literal(Local("write")), written), f.Union(f.Access, f.Built.Type("Boolean"))));

        _ = Assert.IsType<ArrayLiteralExpression>(comparison.Left);
        _ = Assert.IsType<ArrayLiteralExpression>(comparison.Right);
    }

    [Theory]
    [InlineData(true, "==")]
    [InlineData(false, "==")]
    [InlineData(true, "!=")]
    [InlineData(false, "!=")]
    public void ALiteralComparedWithAValueOfTheEnumIsOneAndTheOperandsKeepTheirSides(bool literalFirst, string written)
    {
        var literal = Literal(Local("read"), Local("write"));
        var comparison = Assert.IsType<BinaryExpression>(f.Bind(literalFirst
            ? Equality(literal, Local("read"), written)
            : Equality(Local("read"), literal, written)));

        _ = Assert.IsType<FlagsLiteralExpression>(literalFirst ? comparison.Left : comparison.Right);
        Assert.Equal("read", LocalName(literalFirst ? comparison.Right : comparison.Left));
        Assert.Empty(f.Errors);
    }

    [Fact]
    public void TheLastFallbackOfACoalescingIsAValueOfTheEnum()
    {
        var bound = Assert.IsType<CoalesceExpression>(f.Bind(Coalesce(Local("maybe"), Local("maybe"), Literal(Local("write")))));

        _ = Assert.IsType<FlagsLiteralExpression>(bound.Right);
        Assert.Same(f.Access, bound.Type);
        Assert.Empty(f.Errors);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACastOfALiteralIsTheEnumAndNotAnOptional(bool parenthesized)
    {
        var literal = Literal(Local("read"));

        var cast = f.Bind(Cast("Access", parenthesized ? Parenthesized(literal) : literal));

        Assert.Same(f.Access, cast.Type);
        Assert.Empty(f.Errors);
    }

    [Fact]
    public void EverySwitchArmIsAValueOfTheEnum()
    {
        var bound = Assert.IsType<SwitchExpression>(f.Bind(Selection(Literal(Local("read")), Literal()), f.Access));

        Assert.All(bound.Arms, arm => Assert.IsType<FlagsLiteralExpression>(arm.Result));
        Assert.Same(f.Access, bound.Type);
        Assert.Empty(f.Errors);
    }

    [Theory]
    [InlineData("comparison")]
    [InlineData("literal first")]
    [InlineData("cast")]
    [InlineData("fallback")]
    public void ASwitchOfLiteralsIsAValueOfTheEnumWhereALiteralWouldBe(string position)
    {
        var selection = Parenthesized(Selection(Literal(Local("read")), Literal()));

        var bound = f.Bind(position switch
        {
            "comparison" => Equality(Local("read"), selection),
            "literal first" => Equality(selection, Local("read")),
            "cast" => Cast("Access", selection),
            _ => Coalesce(Local("maybe"), selection),
        });

        var chosen = Assert.Single(BodyWalker.DescendantsAndSelf(bound).OfType<SwitchExpression>());
        Assert.All(chosen.Arms, arm => Assert.IsType<FlagsLiteralExpression>(arm.Result));
        Assert.Empty(f.Errors);
    }

    [Fact]
    public void ALambdaBodyIsAValueOfTheEnumWhereThatIsItsResult()
    {
        var lambda = new LambdaFormExpressionNode { Lambda = Lambda(Literal(Local("read"))) };

        var bound = Assert.IsType<LambdaExpression>(f.Bind(lambda, f.Built.Interner.GetOrCreateFunctionType([f.Integer], f.Access, false)));

        _ = Assert.IsType<FlagsLiteralExpression>(bound.Result);
        Assert.Empty(f.Errors);
    }

    private static ExpressionNode Position()
    {
        return Expression(new IntegerLiteralExpressionPrimaryNode { IntegerLiteral = Token("0") });
    }

    private static string LocalName(Expression expression)
    {
        return Assert.IsType<LocalReferenceExpression>(expression).Local.Name;
    }
}