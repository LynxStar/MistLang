using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

public sealed class TupleRivalTests
{
    private readonly HandBuiltRefinements h = new();
    private readonly IMistType wide;
    private readonly IMistType wideTuple;
    private readonly IMistType textTuple;

    public TupleRivalTests()
    {
        wide = h.Built.Type("Int64");
        wideTuple = Tuple(Union(h.Int, wide), h.String);
        textTuple = Tuple(Union(h.Int, h.String), h.String);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void TuplesOfAUnionThatTakeAValueAreRivalsWhereNoneIsMoreSpecific()
    {
        var stored = HandBuiltRefinements.Local(Tuple(h.Int, h.String));

        Assert.Equal([wideTuple, textTuple], TupleEntry.Rivals(stored, Union(wideTuple, textTuple)));
        Assert.Equal([wideTuple, textTuple], TupleEntry.Rivals(Literal(h.Literal(1), h.Literal("a")), Union(wideTuple, textTuple)));
        Assert.Empty(TupleEntry.Rivals(stored, wideTuple));
        Assert.Empty(TupleEntry.Rivals(stored, Union(wideTuple, h.String)));
        Assert.Empty(TupleEntry.Rivals(stored, Union(wideTuple, Tuple(wide, h.String))));
        Assert.Empty(TupleEntry.Rivals(stored, Union(wideTuple, textTuple, Tuple(h.Int, h.String))));
        Assert.Empty(TupleEntry.Rivals(HandBuiltRefinements.Local(wideTuple), Union(wideTuple, textTuple)));
        Assert.Empty(TupleEntry.Rivals(HandBuiltRefinements.Local(Tuple(h.String, h.String)), Union(wideTuple, textTuple)));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ALiteralWhoseTupleTheBinderChoseHasNoRivals()
    {
        var union = Union(wideTuple, textTuple);
        var chosen = new TupleLiteralExpression(HandBuiltModel.Node(), [h.Literal(1), h.Literal("a")], [null, null], Tuple(h.Int, h.String))
        {
            UnionEntry = (union, wideTuple),
        };

        Assert.Empty(TupleEntry.Rivals(chosen, union));
    }

    [Theory]
    [InlineData("declaration", "MIST0156")]
    [InlineData("nested", "MIST0156")]
    [InlineData("optional", "MIST0156")]
    [InlineData("widening", "MIST0156")]
    [InlineData("cast", "MIST0155")]
    [Trait("Tier", "2")]
    public void ARivalryIsRefusedAtTheValue(string site, string expected)
    {
        var union = Union(wideTuple, textTuple);
        var pair = HandBuiltRefinements.Local(Tuple(h.Int, h.String), "p", 20);
        object body = site switch
        {
            "nested" => Declaration(Tuple(union, h.Int), Literal(pair, h.Literal(1))),
            "optional" => Declaration(Union(wideTuple, textTuple, h.Built.Type("Void")), pair),
            "widening" => new AsExpression(HandBuiltModel.Node(3), pair, union, AsConversionKind.Widening, null, union),
            "cast" => new CastExpression(HandBuiltModel.Node(3), pair, union, [], union),
            _ => Declaration(union, pair),
        };

        var diagnostic = Assert.Single(h.Built.Analyze(new AssignabilityAnalyzer(), body));

        Assert.Equal(expected, diagnostic.Number.Value);
        Assert.Equal(21, diagnostic.Position().Start.Column);
    }

    private static LocalDeclarationStatement Declaration(IMistType type, Expression value)
    {
        return new LocalDeclarationStatement(new LocalVariable("z", type), value);
    }

    private TupleLiteralExpression Literal(Expression first, Expression second)
    {
        return new TupleLiteralExpression(HandBuiltModel.Node(), [first, second], [null, null], Tuple(first.Type, second.Type));
    }

    private IMistType Tuple(params IMistType[] elements)
    {
        return h.Built.Interner.GetOrCreateTupleType(elements);
    }

    private IMistType Union(params IMistType[] constituents)
    {
        return h.Built.Interner.GetOrCreateUnionType(constituents);
    }
}