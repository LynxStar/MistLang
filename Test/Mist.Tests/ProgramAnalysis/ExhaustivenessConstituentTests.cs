using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class ExhaustivenessConstituentTests
{
    private readonly HandBuiltRefinements built = new();

    [Theory]
    [InlineData("refined-test-then-the-rest-by-a-relational-arm")]
    [InlineData("bounded-test-then-the-rest-by-a-refined-test")]
    [InlineData("two-refined-tests-that-partition-it")]
    [InlineData("refined-bool-test-then-the-other-value")]
    [InlineData("refined-long-test-then-the-rest-by-a-relational-arm")]
    public void ARefinedTestCoversItsPartOfAConstituentTheOtherArmsComplete(string caseName)
    {
        Assert.Null(ExhaustivenessAnalyzer.Finding(Optional(caseName)));
    }

    [Theory]
    [InlineData("refined-test-with-a-gap-before-the-relational-arm", "int")]
    [InlineData("refined-test-alone", "int")]
    [InlineData("refined-test-of-another-type-beside-constants", "long")]
    [InlineData("unreadable-refined-test-alone", "string")]
    public void ARefinedTestThatLeavesPartOfAConstituentUncoveredIsReported(string caseName, string missing)
    {
        Assert.Equal([missing], ExhaustivenessAnalyzer.Missing(Optional(caseName)));
    }

    [Theory]
    [InlineData("unreadable-refined-test-beside-the-constant-it-excludes")]
    [InlineData("unreadable-refined-unsigned-test-beside-the-constant-it-excludes")]
    [InlineData("unreadable-refined-real-test-beside-the-constant-it-excludes")]
    [InlineData("unreadable-refined-test-beside-a-relational-arm")]
    [InlineData("unreadable-constants-over-a-constituent-with-finitely-many-values")]
    [InlineData("constants-over-a-type-parameter")]
    [InlineData("every-constant-of-a-newtype-over-a-finite-type")]
    public void AConstituentIsNotReportedWhereAnArmThatMayCoverItCannotBeRead(string caseName)
    {
        Assert.Null(ExhaustivenessAnalyzer.Finding(Optional(caseName)));
    }

    [Theory]
    [InlineData("refined-constituent-partitioned-inside-its-bounds")]
    [InlineData("refined-bool-constituent-with-its-one-value")]
    [InlineData("symbolically-bounded-constituent-with-a-relational-arm")]
    [InlineData("symbolically-bounded-constituent-with-a-constant")]
    [InlineData("regex-constituent-with-a-constant")]
    [InlineData("refined-enum-constituent-with-every-variant-it-admits")]
    public void ARefinedConstituentIsNotReportedForValuesItMayNotHold(string caseName)
    {
        Assert.Null(ExhaustivenessAnalyzer.Finding(Optional(caseName)));
        Assert.Null(ExhaustivenessAnalyzer.Finding(Paired(caseName)));
    }

    [Theory]
    [InlineData("refined-constituent-with-a-gap-inside-its-bounds", "Small")]
    [InlineData("refined-constituent-with-no-arm", "Small")]
    [InlineData("symbolically-bounded-constituent-with-no-arm", "Small")]
    [InlineData("refined-enum-constituent-missing-a-variant-it-admits", "Cool")]
    public void ARefinedConstituentIsReportedForAValueItHolds(string caseName, string missing)
    {
        Assert.Equal([missing], ExhaustivenessAnalyzer.Missing(Optional(caseName)));
        Assert.Equal([$"({missing}, _)"], ExhaustivenessAnalyzer.Missing(Paired(caseName)));
    }

    [Theory]
    [InlineData("tuple-constituent-partitioned-inside-its-element-bounds")]
    [InlineData("tuple-constituent-with-the-one-value-of-its-refined-element")]
    [InlineData("nested-tuple-constituent-partitioned-inside-its-element-bounds")]
    public void ATupleConstituentIsNotReportedForValuesItsRefinedElementsMayNotHold(string caseName)
    {
        Assert.Null(ExhaustivenessAnalyzer.Finding(Optional(caseName)));
    }

    [Theory]
    [InlineData("tuple-constituent-with-a-gap-inside-its-element-bounds")]
    [InlineData("tuple-constituent-missing-a-value-of-its-unrefined-element")]
    public void ATupleConstituentIsReportedForAValueItsElementsHold(string caseName)
    {
        Assert.Equal(["(Small, bool)"], ExhaustivenessAnalyzer.Missing(Optional(caseName)));
    }

    [Theory]
    [InlineData(1, false, "(false, _)")]
    [InlineData(7, false, "(false, _, _, _, _, _, _, _)")]
    [InlineData(7, true, "(false, int, _, _, _, _, _, _), (false, void, _, _, _, _, _, _)")]
    public void ATupleElementIsSplitIntoItsConstituentsOnlyWhereAnArmLooksIntoIt(int optionals, bool looksIntoTheFirst, string witnesses)
    {
        var nothing = built.Built.Type("Void");
        var optional = built.Built.Interner.GetOrCreateUnionType([built.Int, nothing]);
        var wide = built.Built.Interner.GetOrCreateTupleType([built.Bool, .. Enumerable.Repeat(optional, optionals)]);
        Pattern[] rest = [.. Enumerable.Range(0, optionals).Select(_ => new CatchAllPattern(HandBuiltModel.Node(), optional, null))];
        var patterns = new List<Pattern> { new TuplePattern(HandBuiltModel.Node(), [Compare(built.Bool, ComparisonKind.Equal, true), .. rest], wide, null, null) };

        if(looksIntoTheFirst)
        {
            rest[0] = new TypeTestPattern(HandBuiltModel.Node(), built.Int, null, built.Int) { UnionInput = (UnionType)optional };
            patterns.Add(new TuplePattern(HandBuiltModel.Node(), [Compare(built.Bool, ComparisonKind.Equal, true), .. rest], wide, null, null));
        }

        Assert.Equal(witnesses, string.Join(", ", ExhaustivenessAnalyzer.Missing(Switch(wide, patterns))!));
    }

    [Theory]
    [InlineData(false, false, "void")]
    [InlineData(false, true, "(void, _)")]
    [InlineData(true, false, "")]
    [InlineData(true, true, "")]
    public void ATuplePatternLeavesTheAbsenceOfAnOptionalTupleToTheOtherArms(bool withAbsence, bool paired, string witnesses)
    {
        var pair = built.Built.Interner.GetOrCreateTupleType([built.Int, built.Bool]);
        var optional = built.Built.Interner.GetOrCreateUnionType([pair, built.Built.Type("Void")]);
        var outer = built.Built.Interner.GetOrCreateTupleType([optional, built.Bool]);
        Pattern held = Tuple(pair, Any(built.Int), Any(built.Bool));
        Pattern[] arms = withAbsence ? [held, Absent()] : [held];
        var input = paired ? Switch(outer, [.. arms.Select(arm => Tuple(outer, arm, Any(built.Bool)))]) : Switch(optional, arms);

        Assert.Equal(witnesses, string.Join(", ", ExhaustivenessAnalyzer.Missing(input) ?? []));
    }

    [Fact]
    public void ATuplePatternThatFailedToBindLeavesAbsenceUnjudged()
    {
        var pair = built.Built.Interner.GetOrCreateTupleType([built.Int, built.Bool]);
        var optional = built.Built.Interner.GetOrCreateUnionType([pair, built.Built.Type("Void")]);
        var failed = new TuplePattern(HandBuiltModel.Node(), [Any(built.Int), Any(built.Bool)], pair, null, null) { IsFailed = true };

        Assert.Null(ExhaustivenessAnalyzer.Finding(Switch(optional, [failed])));
    }

    [Fact]
    public void ATupleWithMoreConstituentCombinationsThanTheSearchTriesGetsNoVerdict()
    {
        var nothing = built.Built.Type("Void");
        var optional = built.Built.Interner.GetOrCreateUnionType([built.Int, nothing]);
        var wide = built.Built.Interner.GetOrCreateTupleType([.. Enumerable.Repeat(optional, 7)]);
        Pattern[] held = [.. Enumerable.Range(0, 7).Select(_ => new TypeTestPattern(HandBuiltModel.Node(), built.Int, null, built.Int) { UnionInput = (UnionType)optional })];

        Assert.Null(ExhaustivenessAnalyzer.Missing(Switch(wide, [new TuplePattern(HandBuiltModel.Node(), held, wide, null, null)])));
    }

    private SwitchExpression Optional(string caseName)
    {
        var (held, arms) = Case(caseName);
        var nothing = built.Built.Type("Void");
        var optional = built.Built.Interner.GetOrCreateUnionType([held, nothing]);

        return Switch(optional, [.. arms, Absent()]);
    }

    private SwitchExpression Paired(string caseName)
    {
        var (held, arms) = Case(caseName);
        var nothing = built.Built.Type("Void");
        var optional = built.Built.Interner.GetOrCreateUnionType([held, nothing]);
        var pair = built.Built.Interner.GetOrCreateTupleType([optional, built.Bool]);

        return Switch(pair, [.. arms.Append(Absent()).Select(pattern => new TuplePattern(
            HandBuiltModel.Node(), [pattern, new CatchAllPattern(HandBuiltModel.Node(), built.Bool, null)], pair, null, null))]);
    }

    private SwitchExpression Switch(IMistType scrutinee, IReadOnlyList<Pattern> patterns)
    {
        return new SwitchExpression(
            HandBuiltModel.Node(),
            HandBuiltModel.Literal(scrutinee),
            [.. patterns.Select(pattern => new SwitchArm(HandBuiltModel.Node(), pattern, null, built.Literal("result")))],
            built.String);
    }

    private (IMistType Held, Pattern[] Arms) Case(string caseName)
    {
        var integer = built.Int;
        var boolean = built.Bool;
        var wide = built.Built.Type("Int64");
        var small = built.Refine(integer, ComparisonKind.LessThan, 10L, "Small");
        var large = built.Refine(integer, ComparisonKind.GreaterThanOrEqual, 10L, "Large");
        var yes = built.Refine(boolean, ComparisonKind.Equal, true, "Yes");
        var low = HandBuiltRefinements.RefinePattern(wide, Compare(wide, ComparisonKind.LessThanOrEqual, 5L), "Low");
        var floor = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("floor", integer));
        var above = HandBuiltRefinements.RefinePattern(integer, built.Compare(integer, ComparisonKind.GreaterThan, floor), "Above");
        var bounded = HandBuiltRefinements.RefinePattern(integer, built.Compare(integer, ComparisonKind.GreaterThan, floor), "Small");
        var code = built.Regex("a|b", "Code");
        var text = built.String;
        var unsigned = built.Built.Type("UInt64");
        var real = built.Double;
        var nonEmpty = HandBuiltRefinements.RefinePattern(text, new NegatedPattern(HandBuiltModel.Node(), text, Compare(text, ComparisonKind.Equal, "")), "NonEmpty");
        var positive = HandBuiltRefinements.RefinePattern(unsigned, Compare(unsigned, ComparisonKind.GreaterThan, 0UL), "Positive");
        var nonZero = HandBuiltRefinements.RefinePattern(real, new NegatedPattern(HandBuiltModel.Node(), real, Compare(real, ComparisonKind.Equal, 0.0)), "NonZero");
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        var flag = HandBuiltModel.Newtype("Flag", boolean);
        var color = new EnumType("Color", "Probe", new Scope(null), null, new EnumDeclarationNode()) { UnderlyingType = integer };
        var red = EnumRefinementModel.Member(color, "Red", HandBuiltModel.Literal(integer, 1L));
        var green = EnumRefinementModel.Member(color, "Green", HandBuiltModel.Literal(integer, 2L));
        var blue = EnumRefinementModel.Member(color, "Blue", HandBuiltModel.Literal(integer, 3L));
        var pair = built.Built.Interner.GetOrCreateTupleType([small, boolean]);
        var sure = built.Built.Interner.GetOrCreateTupleType([yes, integer]);
        var outer = built.Built.Interner.GetOrCreateTupleType([pair, integer]);
        var below = Compare(integer, ComparisonKind.LessThan, 5L);
        var rest = new ConjunctionPattern(HandBuiltModel.Node(), integer, [Compare(integer, ComparisonKind.GreaterThanOrEqual, 5L), Compare(integer, ComparisonKind.LessThan, 10L)]);
        var cool = HandBuiltRefinements.RefinePattern(color, new NegatedPattern(HandBuiltModel.Node(), color, built.Compare(color, ComparisonKind.Equal, red)), "Cool");

        return caseName switch
        {
            "refined-test-then-the-rest-by-a-relational-arm" => (integer, [Refined(small), Compare(integer, ComparisonKind.GreaterThanOrEqual, 10L)]),
            "bounded-test-then-the-rest-by-a-refined-test" => (integer,
            [
                new ConjunctionPattern(HandBuiltModel.Node(), integer, [new TypeTestPattern(HandBuiltModel.Node(), integer, null), Compare(integer, ComparisonKind.LessThan, 10L)]),
                Refined(large),
            ]),
            "two-refined-tests-that-partition-it" => (integer, [Refined(small), Refined(large)]),
            "refined-bool-test-then-the-other-value" => (boolean, [Refined(yes), Compare(boolean, ComparisonKind.Equal, false)]),
            "refined-long-test-then-the-rest-by-a-relational-arm" => (wide, [Refined(low), Compare(wide, ComparisonKind.GreaterThan, 5L)]),
            "refined-test-with-a-gap-before-the-relational-arm" => (integer, [Refined(small), Compare(integer, ComparisonKind.GreaterThan, 10L)]),
            "refined-test-alone" => (integer, [Refined(small)]),
            "refined-test-of-another-type-beside-constants" => (wide, [Refined(small), Compare(wide, ComparisonKind.Equal, 5L)]),
            "unreadable-refined-test-beside-a-relational-arm" => (integer, [Refined(above), Compare(integer, ComparisonKind.GreaterThan, 10L)]),
            "refined-constituent-partitioned-inside-its-bounds" => (small,
            [
                Compare(integer, ComparisonKind.LessThan, 5L),
                new ConjunctionPattern(HandBuiltModel.Node(), integer, [Compare(integer, ComparisonKind.GreaterThanOrEqual, 5L), Compare(integer, ComparisonKind.LessThan, 10L)]),
            ]),
            "refined-bool-constituent-with-its-one-value" => (yes, [Compare(boolean, ComparisonKind.Equal, true)]),
            "symbolically-bounded-constituent-with-a-relational-arm" => (above, [Compare(integer, ComparisonKind.GreaterThan, 10L)]),
            "symbolically-bounded-constituent-with-a-constant" => (above, [Compare(integer, ComparisonKind.Equal, 11L)]),
            "regex-constituent-with-a-constant" => (code, [Compare(built.String, ComparisonKind.Equal, "a")]),
            "refined-constituent-with-a-gap-inside-its-bounds" => (small, [Compare(integer, ComparisonKind.LessThan, 5L), Compare(integer, ComparisonKind.GreaterThan, 5L)]),
            "refined-constituent-with-no-arm" => (small, []),
            "symbolically-bounded-constituent-with-no-arm" => (bounded, []),
            "unreadable-refined-test-alone" => (text, [Refined(nonEmpty)]),
            "unreadable-refined-test-beside-the-constant-it-excludes" => (text, [Refined(nonEmpty), Compare(text, ComparisonKind.Equal, "")]),
            "unreadable-refined-unsigned-test-beside-the-constant-it-excludes" => (unsigned, [Refined(positive), Compare(unsigned, ComparisonKind.Equal, 0UL)]),
            "unreadable-refined-real-test-beside-the-constant-it-excludes" => (real, [Refined(nonZero), Compare(real, ComparisonKind.Equal, 0.0)]),
            "unreadable-constants-over-a-constituent-with-finitely-many-values" => (boolean,
            [
                built.Compare(boolean, ComparisonKind.Equal, HandBuiltRefinements.Local(boolean, "on")),
                built.Compare(boolean, ComparisonKind.Equal, HandBuiltRefinements.Local(boolean, "off")),
            ]),
            "refined-enum-constituent-with-every-variant-it-admits" => (cool, [built.Compare(color, ComparisonKind.Equal, green), built.Compare(color, ComparisonKind.Equal, blue)]),
            "refined-enum-constituent-missing-a-variant-it-admits" => (cool, [built.Compare(color, ComparisonKind.Equal, red), built.Compare(color, ComparisonKind.Equal, blue)]),
            "tuple-constituent-partitioned-inside-its-element-bounds" => (pair, [Tuple(pair, below, Any(boolean)), Tuple(pair, rest, Any(boolean))]),
            "tuple-constituent-with-the-one-value-of-its-refined-element" => (sure, [Tuple(sure, Compare(boolean, ComparisonKind.Equal, true), Any(integer))]),
            "nested-tuple-constituent-partitioned-inside-its-element-bounds" => (outer,
            [
                Tuple(outer, Tuple(pair, below, Any(boolean)), Any(integer)),
                Tuple(outer, Tuple(pair, rest, Any(boolean)), Any(integer)),
            ]),
            "tuple-constituent-with-a-gap-inside-its-element-bounds" => (pair, [Tuple(pair, below, Any(boolean))]),
            "tuple-constituent-missing-a-value-of-its-unrefined-element" => (pair, [Tuple(pair, Any(small), Compare(boolean, ComparisonKind.Equal, true))]),
            "every-constant-of-a-newtype-over-a-finite-type" => (flag, [Compare(flag, ComparisonKind.Equal, true), Compare(flag, ComparisonKind.Equal, false)]),
            "constants-over-a-type-parameter" => (parameter, [Compare(parameter, ComparisonKind.Equal, true), Compare(parameter, ComparisonKind.Equal, false)]),
            _ => throw new ArgumentOutOfRangeException(nameof(caseName)),
        };
    }

    private static TuplePattern Tuple(IMistType type, params Pattern[] elements)
    {
        return new TuplePattern(HandBuiltModel.Node(), elements, type, null, null);
    }

    private static CatchAllPattern Any(IMistType type)
    {
        return new CatchAllPattern(HandBuiltModel.Node(), type, null);
    }

    private TypeTestPattern Absent()
    {
        return new TypeTestPattern(HandBuiltModel.Node(), built.Built.Type("Void"), null) { TestsAbsence = true };
    }

    private static TypeTestPattern Refined(RefinedType type)
    {
        return new TypeTestPattern(HandBuiltModel.Node(), type, new LocalVariable("held", type), refinement: type.Predicate);
    }

    private static ComparisonPattern Compare(IMistType type, ComparisonKind kind, object bound)
    {
        return new ComparisonPattern(HandBuiltModel.Node(), type, kind, HandBuiltModel.Literal(type, bound));
    }
}