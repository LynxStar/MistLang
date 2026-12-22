using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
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
    [InlineData("unreadable-refined-test-beside-a-relational-arm", "int")]
    public void ARefinedTestThatLeavesPartOfAConstituentUncoveredIsReported(string caseName, string missing)
    {
        Assert.Equal([missing], ExhaustivenessAnalyzer.Missing(Optional(caseName)));
    }

    private SwitchExpression Optional(string caseName)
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

        (IMistType Held, Pattern[] Arms) switched = caseName switch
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
            _ => throw new ArgumentOutOfRangeException(nameof(caseName)),
        };

        var nothing = built.Built.Type("Void");
        var optional = built.Built.Interner.GetOrCreateUnionType([switched.Held, nothing]);
        Pattern[] patterns = [.. switched.Arms, new TypeTestPattern(HandBuiltModel.Node(), nothing, null) { TestsAbsence = true }];

        return new SwitchExpression(
            HandBuiltModel.Node(),
            HandBuiltModel.Literal(optional),
            [.. patterns.Select(pattern => new SwitchArm(HandBuiltModel.Node(), pattern, null, built.Literal("result")))],
            built.String);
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