using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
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

        Assert.Equal([wideTuple, textTuple], TupleEntry.Rivals(h.Built.Interner.Emitted, stored, Union(wideTuple, textTuple)));
        Assert.Equal([wideTuple, textTuple], TupleEntry.Rivals(h.Built.Interner.Emitted, Literal(h.Literal(1), h.Literal("a")), Union(wideTuple, textTuple)));
        Assert.Empty(TupleEntry.Rivals(h.Built.Interner.Emitted, stored, wideTuple));
        Assert.Empty(TupleEntry.Rivals(h.Built.Interner.Emitted, stored, Union(wideTuple, h.String)));
        Assert.Empty(TupleEntry.Rivals(h.Built.Interner.Emitted, stored, Union(wideTuple, Tuple(wide, h.String))));
        Assert.Empty(TupleEntry.Rivals(h.Built.Interner.Emitted, stored, Union(wideTuple, textTuple, Tuple(h.Int, h.String))));
        Assert.Empty(TupleEntry.Rivals(h.Built.Interner.Emitted, HandBuiltRefinements.Local(wideTuple), Union(wideTuple, textTuple)));
        Assert.Empty(TupleEntry.Rivals(h.Built.Interner.Emitted, HandBuiltRefinements.Local(Tuple(h.String, h.String)), Union(wideTuple, textTuple)));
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

        Assert.Empty(TupleEntry.Rivals(h.Built.Interner.Emitted, chosen, union));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AnOptionalReferenceIsNoRivalOfTheReferenceSinceCSharpReadsThemAlike()
    {
        var stored = HandBuiltRefinements.Local(Tuple(h.String, h.Int));
        var nothing = h.Built.Type("Void");
        var optional = Union(h.String, nothing);

        Assert.Empty(TupleEntry.Rivals(h.Built.Interner.Emitted, stored, Union(Tuple(optional, h.Int), Tuple(h.String, wide))));
        Assert.Empty(TupleEntry.Rivals(h.Built.Interner.Emitted, stored, Union(Tuple(h.String, Union(h.Int, nothing)), Tuple(optional, h.Int))));
        Assert.Equal(2, TupleEntry.Rivals(h.Built.Interner.Emitted, stored, Union(Tuple(optional, wide), Tuple(h.String, Union(h.Int, nothing)))).Count);
        Assert.Equal(2, TupleEntry.Rivals(h.Built.Interner.Emitted, HandBuiltRefinements.Local(Tuple(h.Int, h.Int)), Union(Tuple(Union(h.Int, nothing), h.Int), Tuple(h.Int, wide))).Count);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AConstantRivalsByItsValue()
    {
        var small = h.Refine(h.Int, ComparisonKind.LessThan, 10L, "Small");
        var narrow = Union(Tuple(h.Built.Type("Byte"), wide), Tuple(wide, h.Int));
        var refined = Union(Tuple(Union(small, wide), h.String), Tuple(Union(small, h.String), h.String));

        Assert.Equal(2, TupleEntry.Rivals(h.Built.Interner.Emitted, Literal(h.Literal(1), h.Literal(2)), narrow).Count);
        Assert.Empty(TupleEntry.Rivals(h.Built.Interner.Emitted, Literal(h.Literal(300), h.Literal(2)), narrow));
        Assert.Empty(TupleEntry.Rivals(h.Built.Interner.Emitted, Literal(HandBuiltRefinements.Local(h.Int), h.Literal(2)), narrow));
        Assert.Empty(TupleEntry.Rivals(h.Built.Interner.Emitted, Literal(h.Literal(1), h.Literal(2)), Union(narrow, Tuple(h.Int, h.Int))));
        Assert.Equal(2, TupleEntry.Rivals(h.Built.Interner.Emitted, Literal(h.Literal(3), h.Literal("a")), refined).Count);
        Assert.Empty(TupleEntry.Rivals(h.Built.Interner.Emitted, Literal(h.Literal(30), h.Literal("a")), refined));
        Assert.Empty(TupleEntry.Rivals(h.Built.Interner.Emitted, Literal(HandBuiltRefinements.Local(h.Int), h.Literal("a")), refined));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnArmIsNoRivalryWhereTheTypeOfAllTheArmsChooses()
    {
        var union = Union(wideTuple, textTuple);
        var pair = HandBuiltRefinements.Local(Tuple(h.Int, h.String), "p", 20);
        var wider = HandBuiltRefinements.Local(Tuple(wide, h.String));
        var other = HandBuiltRefinements.Local(Tuple(h.String, h.String));

        Assert.Empty(Reported(Switch(union, pair, wider)));
        Assert.Empty(Reported(Switch(union, Switch(union, pair, pair), wider)));
        Assert.Equal(["MIST0156"], Reported(Switch(union, pair, other)));
        Assert.Equal(["MIST0156", "MIST0156"], Reported(Switch(union, pair, pair)));
    }

    private IEnumerable<string> Reported(SwitchExpression choice)
    {
        return h.Built.Analyze(new AssignabilityAnalyzer(), Declaration(choice.Type, choice)).Select(diagnostic => diagnostic.Number.Value);
    }

    private static SwitchExpression Switch(IMistType type, params Expression[] results)
    {
        var number = HandBuiltModel.Class("Number");
        return new SwitchExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(number, "n"),
            [.. results.Select(result => new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), number, null), null, result))], type);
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