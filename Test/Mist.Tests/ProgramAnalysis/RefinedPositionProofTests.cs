using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class RefinedPositionProofTests
{
    public static TheoryData<string, string, bool, string?> ReadElements { get; } = new()
    {
        { "Int32", "Pos", false, "MIST0272" },
        { "Pos", "Adult", false, "MIST0273" },
        { "Int32", "BigPos", true, "MIST0272" },
        { "Adult", "Pos", false, null },
        { "Pos", "Pos", false, null },
        { "Pos", "BigPos", true, null },
        { "Pos", "Int32", false, null },
        { "Int32", "Int64", true, null },
    };

    [Theory]
    [MemberData(nameof(ReadElements))]
    public void ATypedDeconstructionTargetMeetsItsRefinedType(string element, string variable, bool converts, string? expected)
    {
        var h = new HandBuiltRefinements();
        var types = ElementTypes(h);
        var pair = HandBuiltRefinements.Local(h.Built.Interner.GetOrCreateTupleType([h.Int, types[element]]), "pair", offset: 24);
        var statement = new TupleDeconstructionStatement(
            [new LocalVariable("a", h.Int), new LocalVariable("b", types[variable])], pair,
            [null, converts ? Widened(pair, types[element], types["Int64"]) : null])
        { HasExplicitTypes = true };

        var findings = h.Built.Analyze(new RefinementAnalyzer(), statement);

        AssertReportedAtTheValue(findings, expected);
    }

    private static Dictionary<string, IMistType> ElementTypes(HandBuiltRefinements h)
    {
        var wide = h.Built.Type("Int64");
        return new Dictionary<string, IMistType>
        {
            ["Int32"] = h.Int,
            ["Int64"] = wide,
            ["Pos"] = h.Refine(h.Int, ComparisonKind.GreaterThan, 0L, "Pos"),
            ["Adult"] = h.Refine(h.Int, ComparisonKind.GreaterThanOrEqual, 18L, "Adult"),
            ["BigPos"] = h.Refine(wide, ComparisonKind.GreaterThan, h.Literal(0L, wide), "BigPos"),
        };
    }

    private static ImplicitConversionExpression Widened(Expression source, IMistType element, IMistType wide)
    {
        return new ImplicitConversionExpression(source.Node, new ElementReadExpression(source.Node, element), wide, []);
    }

    [Theory]
    [InlineData("violating literal", "Int32", "MIST0271")]
    [InlineData("violating literal", "Pos", "MIST0271")]
    [InlineData("unproven local", "Pos", "MIST0272")]
    [InlineData("admitted literal", "Pos", null)]
    [InlineData("refined local", "Pos", null)]
    [InlineData("unrefined present type", "Int32", null)]
    public void ACoalescesFallbackMeetsTheRefinedPresentTypeWhateverHoldsTheResult(string fallback, string holder, string? expected)
    {
        var h = new HandBuiltRefinements();
        var positive = h.Refine(h.Int, ComparisonKind.GreaterThan, 0L, "Pos");
        var present = fallback == "unrefined present type" ? h.Int : positive;
        var maybe = HandBuiltRefinements.Local(h.Built.Interner.GetOrCreateUnionType([present, h.Built.Type("Void")]), "maybe", offset: 3);
        var coalesce = new CoalesceExpression(HandBuiltModel.Node(3), maybe, Value(h, fallback, positive), present);

        var findings = h.Built.Analyze(new RefinementAnalyzer(), HandBuiltRefinements.Need(coalesce, holder == "Pos" ? positive : h.Int));

        AssertReportedAtTheValue(findings, expected);
    }

    [Theory]
    [InlineData("violating literal", "MIST0271")]
    [InlineData("unproven local", "MIST0272")]
    [InlineData("admitted literal", null)]
    [InlineData("refined local", null)]
    [InlineData("unrefined field", null)]
    public void ADefaultBlockEntryMeetsTheRefinedTypeOfTheFieldItFills(string entry, string? expected)
    {
        var h = new HandBuiltRefinements();
        var positive = h.Refine(h.Int, ComparisonKind.GreaterThan, 0L, "Pos");
        var field = new Field("R", entry == "unrefined field" ? h.Int : positive, default, new MemberModifiers());
        var root = new SourceRoot(Value(h, entry, positive), null, MistAssembly.Synthetic, Member: null) { Initializes = field, DefaultOverridePath = ["R"] };

        var findings = h.Built.Analyze(new RefinementAnalyzer(), [root]);

        AssertReportedAtTheValue(findings, expected);
    }

    [Theory]
    [InlineData("violating literal", "MIST0271")]
    [InlineData("unproven local", "MIST0272")]
    [InlineData("admitted literal", null)]
    [InlineData("refined local", null)]
    [InlineData("unrefined indexer", null)]
    public void AnIndexersExpressionBodyMeetsItsRefinedType(string body, string? expected)
    {
        var h = new HandBuiltRefinements();
        var positive = h.Refine(h.Int, ComparisonKind.GreaterThan, 0L, "Pos");
        var value = Value(h, body, positive);
        var indexer = new Indexer(body == "unrefined indexer" ? h.Int : positive, [new Parameter("i", h.Int)], default)
        {
            Getter = new PropertyAccessor { ExpressionBody = value },
        };

        var findings = h.Built.Analyze(new RefinementAnalyzer(), value, member: indexer);

        AssertReportedAtTheValue(findings, expected);
    }

    [Theory]
    [InlineData("violating literal", "MIST0271")]
    [InlineData("unproven local", "MIST0272")]
    [InlineData("admitted literal", null)]
    [InlineData("refined local", null)]
    [InlineData("unrefined target", null)]
    public void ATupleLiteralsElementMeetsTheRefinedTargetItIsDeconstructedInto(string element, string? expected)
    {
        var h = new HandBuiltRefinements();
        var positive = h.Refine(h.Int, ComparisonKind.GreaterThan, 0L, "Pos");
        var value = Value(h, element, positive);
        var literal = new TupleLiteralExpression(HandBuiltModel.Node(3), [value, h.Literal(2L, offset: 3)], [null, null], h.Built.Interner.GetOrCreateTupleType([value.Type, h.Int]));
        var statement = new TupleDeconstructionStatement(
            [new LocalVariable("a", element == "unrefined target" ? h.Int : positive), new LocalVariable("b", h.Int)], literal)
        { HasExplicitTypes = true };

        var findings = h.Built.Analyze(new RefinementAnalyzer(), statement);

        AssertReportedAtTheValue(findings, expected);
    }

    [Theory]
    [InlineData("coalesce fallback", "violating literal", "Pos", "Int32", null)]
    [InlineData("coalesce fallback", "unproven local", "Pos", "Int32", null)]
    [InlineData("coalesce fallback", "violating literal", "Pos", "Int64", "MIST0271")]
    [InlineData("indexer getter", "violating literal", "Pos", "Int32", null)]
    [InlineData("indexer getter", "unproven local", "Pos", "Int32", null)]
    [InlineData("indexer getter", "unproven local", "Pos", "Int64", "MIST0272")]
    [InlineData("deconstructed literal", "violating literal", "Pos", "Int32", null)]
    [InlineData("deconstructed literal", "unproven local", "Pos", "Int32", null)]
    [InlineData("deconstructed literal", "violating literal", "Pos", "Int64", "MIST0271")]
    [InlineData("default entry", "violating literal", "Pos", "Int32", "MIST0271")]
    [InlineData("deconstructed variable", "unproven local", "Pos", "Int32", "MIST0272")]
    [InlineData("coalesce fallback", "violating literal", "Ratio", "Int64", null)]
    [InlineData("coalesce fallback", "fitting literal", "Digit", "Int64", "MIST0271")]
    [InlineData("indexer getter", "unproven local", "Ratio", "Int64", null)]
    [InlineData("indexer getter", "fitting literal", "Digit", "Int64", "MIST0271")]
    [InlineData("deconstructed literal", "violating literal", "Ratio", "Int64", null)]
    [InlineData("deconstructed literal", "fitting literal", "Digit", "Int64", "MIST0271")]
    [InlineData("default entry", "violating literal", "Ratio", "Int32", null)]
    [InlineData("default entry", "violating literal", "Ratio", "Int64", null)]
    [InlineData("default entry", "fitting literal", "Digit", "Int64", "MIST0271")]
    [InlineData("deconstructed variable", "unproven local", "Ratio", "Int32", null)]
    [InlineData("deconstructed variable", "unproven local", "Ratio", "Int64", null)]
    [InlineData("deconstructed variable", "unproven local", "Pos", "Int64", "MIST0272")]
    public void AValueOwesNoProofWhereItEntersAUnionAsItsPlainConstituent(string position, string written, string refined, string plain, string? expected)
    {
        var h = new HandBuiltRefinements();
        var stated = refined switch
        {
            "Ratio" => h.Between(h.Double, 0.0, 1.0, refined),
            "Digit" => h.Refine(h.Built.Type("Byte"), ComparisonKind.LessThan, 10L, refined),
            _ => h.Refine(h.Int, ComparisonKind.GreaterThan, 0L, refined),
        };
        var union = h.Built.Interner.GetOrCreateUnionType([stated, h.Built.Type(plain)]);
        var value = Value(h, written, stated);
        var pair = h.Built.Interner.GetOrCreateTupleType([value.Type, h.Int]);

        var findings = position switch
        {
            "coalesce fallback" => h.Built.Analyze(new RefinementAnalyzer(), HandBuiltRefinements.Evaluate(new CoalesceExpression(
                HandBuiltModel.Node(3), HandBuiltRefinements.Local(h.Built.Interner.GetOrCreateUnionType([union, h.Built.Type("Void")]), "maybe", offset: 3), value, union))),
            "indexer getter" => h.Built.Analyze(new RefinementAnalyzer(), value, member: new Indexer(union, [new Parameter("i", h.Int)], default)
            {
                Getter = new PropertyAccessor { ExpressionBody = value },
            }),
            "default entry" => h.Built.Analyze(new RefinementAnalyzer(), [new SourceRoot(value, null, MistAssembly.Synthetic, Member: null)
            {
                Initializes = new Field("R", union, default, new MemberModifiers()),
                DefaultOverridePath = ["R"],
            }]),
            _ => h.Built.Analyze(new RefinementAnalyzer(), new TupleDeconstructionStatement(
                [new LocalVariable("a", union), new LocalVariable("b", h.Int)],
                position == "deconstructed variable"
                    ? HandBuiltRefinements.Local(pair, "pair", offset: 24)
                    : new TupleLiteralExpression(HandBuiltModel.Node(3), [value, h.Literal(2L, offset: 3)], [null, null], pair))
            { HasExplicitTypes = true }),
        };

        AssertReportedAtTheValue(findings, expected);
    }

    private static Expression Value(HandBuiltRefinements h, string value, IMistType refined)
    {
        return value switch
        {
            "admitted literal" => h.Literal(7L, offset: 24),
            "fitting literal" => h.Literal(50L, offset: 24),
            "refined local" => HandBuiltRefinements.Local(refined, offset: 24),
            "unproven local" => HandBuiltRefinements.Local(h.Int, offset: 24),
            _ => h.Literal(-4L, offset: 24),
        };
    }

    private static void AssertReportedAtTheValue(IReadOnlyList<Diagnostic> findings, string? expected)
    {
        if(expected is null)
        {
            Assert.Empty(findings);
            return;
        }

        var finding = Assert.Single(findings);
        Assert.Equal(expected, finding.Number.Value);
        Assert.Equal(25, finding.Position().Start.Column);
    }
}