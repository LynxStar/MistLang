using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class ConstituentVoidReachTests
{
    private readonly HandBuiltRefinements h = new();

    [Theory]
    [InlineData("property", "None")]
    [InlineData("empty-property", "None")]
    [InlineData("typed-property", "None")]
    [InlineData("refined-property", "None")]
    [InlineData("list", "None")]
    [InlineData("open-list", "None")]
    [InlineData("property-and-list", "None")]
    [InlineData("property-or-list", "None")]
    [InlineData("property-or-absence", "Whole")]
    [InlineData("failed-property", "Unknown")]
    [InlineData("failed-list", "Unknown")]
    [InlineData("not-property", "Unknown")]
    [InlineData("absence", "Whole")]
    [InlineData("type-test", "None")]
    [InlineData("constant", "None")]
    [InlineData("comparison", "None")]
    [InlineData("tuple", "None")]
    [InlineData("catch-all", "Whole")]
    [InlineData("regex", "Unknown")]
    public void AbsenceIsReachedOnlyByAPatternThatMayHoldIt(string kind, string reach)
    {
        var absent = h.Built.Type("Void");
        var optional = new UnionType([h.String, absent]);

        Assert.Equal(reach, PatternReading.Of(Build(kind), optional).Reach(absent, h.Built.Interner).ToString());
    }

    [Theory]
    [InlineData("property")]
    [InlineData("typed-property")]
    [InlineData("list")]
    public void AStructuralPatternLeavesAPresentConstituentToBeRead(string kind)
    {
        Assert.Equal(ConstituentReach.Read, PatternReading.Of(Build(kind), h.String).Reach(h.String, h.Built.Interner));
    }

    [Theory]
    [InlineData("property")]
    [InlineData("open-list")]
    public void AnOptionalSwitchedOnlyOverAStructuralPatternMissesVoid(string kind)
    {
        var optional = new UnionType([h.String, h.Built.Type("Void")]);

        Assert.Equal(["void"], Missing(optional, Build(kind)));
        Assert.Null(ExhaustivenessAnalyzer.Finding(Switch(optional, Build(kind), Build("absence"))));
        Assert.Null(ExhaustivenessAnalyzer.Finding(Switch(optional, Build(kind), Build("catch-all"))));
    }

    [Fact]
    public void AWiderUnionSwitchedOverItsPresentConstituentsMissesVoid()
    {
        var wide = new UnionType([h.String, h.Int, h.Built.Type("Void")]);
        var integer = new TypeTestPattern(HandBuiltModel.Node(), h.Int, null, h.Int);

        Assert.Equal(["void"], Missing(wide, Build("typed-property"), integer));
        Assert.Null(ExhaustivenessAnalyzer.Finding(Switch(new UnionType([h.String, h.Int]), Build("typed-property"), integer)));
    }

    [Fact]
    public void AnOptionalPropertyKeepsTheMemberAndLeavesAbsenceUnmatched()
    {
        var absent = h.Built.Type("Void");
        var optional = new UnionType([h.String, absent]);
        var reading = Assert.IsType<PatternReading.Properties>(PatternReading.Of(Build("typed-property"), optional));
        var member = Assert.Single(reading.Members);

        Assert.Same(h.String, reading.Target?.Type);
        Assert.Same(((PropertyResult)member.Part.Member).Property, member.Storage);
        Assert.Same(h.Int, member.Value.Input);
        Assert.Equal(ConstituentReach.Read, reading.Reach(h.String, h.Built.Interner));
        Assert.Equal(ConstituentReach.None, reading.Reach(absent, h.Built.Interner));
    }

    [Fact]
    public void ASelectedTupleCoversItsArmAlternativeButItsPartsStillNeedChecksInsideAProduct()
    {
        var node = HandBuiltModel.Node();
        var pair = new TupleType([h.Int, h.Bool]);
        var input = new UnionType([h.String, pair]);
        var text = new TypeTestPattern(node, h.String, null, h.String);
        var selected = new TuplePattern(node, [h.Compare(h.Int, ComparisonKind.Equal, 1), new CatchAllPattern(node, h.Bool, null)], pair, null, null)
        {
            Constituent = pair,
            CorrelatedInput = input,
        };
        var choice = new DisjunctionPattern(node, input, [text, new DisjunctionPattern(node, input, [selected, text])]);
        var alternatives = PatternReading.Of(choice, input).Alternatives().ToList();

        Assert.Equal([text, selected, text], alternatives.Select(arm => arm.Source));
        Assert.Equal(ConstituentReach.Whole, alternatives[1].Reach(pair, h.Built.Interner));
        Assert.Equal(ConstituentReach.None, alternatives[1].Reach(h.String, h.Built.Interner));

        var outer = new TupleType([input, h.Bool]);
        var nested = new TuplePattern(node, [selected, new CatchAllPattern(node, h.Bool, null)], outer, null, null);
        var product = Assert.IsType<PatternReading.Tuple>(PatternReading.Of(nested, outer));
        Assert.Equal(ConstituentReach.Read, product.Elements[0].Reach(pair, h.Built.Interner));
    }

    private static IReadOnlyList<string>? Missing(IMistType scrutinee, params Pattern[] patterns)
    {
        return ExhaustivenessAnalyzer.Missing(Switch(scrutinee, patterns));
    }

    private static SwitchExpression Switch(IMistType scrutinee, params Pattern[] patterns)
    {
        return new SwitchExpression(
            HandBuiltModel.Node(), HandBuiltModel.Literal(scrutinee),
            [.. patterns.Select(pattern => new SwitchArm(HandBuiltModel.Node(), pattern, null, HandBuiltModel.Literal(scrutinee)))], scrutinee);
    }

    private Pattern Build(string kind)
    {
        var node = HandBuiltModel.Node();
        var text = h.String;
        var pair = h.Built.Interner.GetOrCreateTupleType([h.Int, h.Bool]);
        var size = new Property("Length", h.Int, new MemberModifiers { IsIntrinsic = true }) { DeclaringType = h.Built.Type("String") };
        PropertySubpattern[] sized = [new(node, "Length", h.Compare(h.Int, ComparisonKind.GreaterThanOrEqual, 0), h.Int, new PropertyResult(size, text, []))];
        var property = new PropertyPattern(node, text, sized);
        var notEmpty = new NegatedPattern(node, text, h.Compare(text, ComparisonKind.Equal, ""));
        var filled = HandBuiltRefinements.RefinePattern(text, notEmpty, "NonEmpty");
        var open = new ListPattern(node, [new ListPatternElement(null, true, null)], text);

        return kind switch
        {
            "property" => property,
            "empty-property" => new PropertyPattern(node, text, []),
            "typed-property" => new PropertyPattern(node, text, sized, typeTest: new TypeTestPattern(node, text, null, text)),
            "refined-property" => new PropertyPattern(node, filled, sized, typeTest: new TypeTestPattern(node, filled, null, text, notEmpty)),
            "list" => new ListPattern(node, [], text),
            "open-list" => open,
            "property-and-list" => new ConjunctionPattern(node, text, [property, open]),
            "property-or-list" => new DisjunctionPattern(node, text, [property, open]),
            "property-or-absence" => new DisjunctionPattern(node, text, [property, Build("absence")]),
            "failed-property" => new PropertyPattern(node, text, sized) { IsFailed = true },
            "failed-list" => new ListPattern(node, [], text) { IsFailed = true },
            "not-property" => new NegatedPattern(node, text, property),
            "absence" => new TypeTestPattern(node, h.Built.Type("Void"), null) { TestsAbsence = true },
            "type-test" => new TypeTestPattern(node, text, null),
            "constant" => h.Compare(text, ComparisonKind.Equal, "a"),
            "comparison" => h.Compare(h.Int, ComparisonKind.GreaterThan, 0),
            "tuple" => new TuplePattern(node, [new CatchAllPattern(node, h.Int, null), new CatchAllPattern(node, h.Bool, null)], pair, null, null),
            "catch-all" => new CatchAllPattern(node, text, null),
            "regex" => new RegexPattern(node, text, "a+"),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
    }
}