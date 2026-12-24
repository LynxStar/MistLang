using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

public sealed class ArmContainmentTests
{
    private readonly HandBuiltRefinements h = new();

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("optional-ulong-beyond-long")]
    [InlineData("carrier-constituent-twice")]
    [InlineData("carrier-refined-constituent-twice")]
    [InlineData("carrier-empty-property-pattern-after-constituent")]
    [InlineData("carrier-derived-test-after-its-whole-constituent")]
    [InlineData("tuple-product")]
    [InlineData("tuple-covered-only-by-arms-together")]
    [InlineData("tuple-type-test-of-the-tuple")]
    [InlineData("tuple-nested")]
    [InlineData("tuple-optional-element")]
    [InlineData("tuple-ulong-element")]
    [InlineData("tuple-negated-box")]
    [InlineData("real-refined-test-holds-a-comparison-inside-it")]
    [InlineData("text-test-holds-a-constant")]
    [InlineData("text-refined-test-holds-a-constant")]
    [InlineData("text-refined-test-holds-a-constant-of-an-optional")]
    [InlineData("text-refined-property-test-holds-a-constant")]
    [InlineData("text-disjunction-holds-a-constant")]
    [InlineData("text-every-shape-holds-a-constant")]
    [InlineData("text-test-inside-a-tuple-holds-a-constant")]
    [InlineData("text-test-of-an-unknown-holds-a-constant")]
    [InlineData("integer-test-of-an-unknown-holds-a-constant")]
    [InlineData("text-open-list-and-zero-length-hold-the-empty-text")]
    [InlineData("text-open-list-and-zero-length-hold-a-constant")]
    [InlineData("text-at-least-one-and-zero-length-hold-a-constant")]
    [InlineData("text-above-zero-and-zero-length-hold-a-constant")]
    [InlineData("text-zero-length-and-open-list-hold-a-constant")]
    [InlineData("text-every-length-holds-a-constant")]
    [InlineData("text-typed-lengths-hold-a-constant")]
    [InlineData("text-repeated-length-holds-its-meet")]
    [InlineData("text-lengths-hold-a-constant-of-an-optional")]
    [InlineData("text-lengths-inside-a-tuple-hold-a-constant")]
    public void AnArmEarlierArmsContain_IsUnreachable(string shape)
    {
        var (input, earlier, later) = Arms(shape);
        var finding = PatternAnalyzer.ArmFinding(earlier, later, input, h.Built.Interner);
        Assert.True(finding?.Number.Value == "MIST0199", $"{shape}: {finding?.Number.Value ?? "silence"}");
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("optional-every-partition")]
    [InlineData("optional-negation-holds-absence")]
    [InlineData("optional-reference-partitions")]
    [InlineData("tuple-catch-all-after-every-box")]
    [InlineData("text-constant-and-its-negation-hold-everything")]
    [InlineData("optional-partial-overlap")]
    [InlineData("optional-value-arms-leave-absence")]
    [InlineData("optional-reference-value-unread")]
    [InlineData("carrier-catch-all-after-every-constituent")]
    [InlineData("carrier-other-constituent")]
    [InlineData("carrier-derived-test-covers-part-of-a-constituent")]
    [InlineData("tuple-partial")]
    [InlineData("tuple-gap-between-arms")]
    [InlineData("tuple-unreadable-element")]
    [InlineData("tuple-ulong-below-the-sign-boundary")]
    [InlineData("tuple-negated-box-leaves-its-complement")]
    [InlineData("real-refined-test-leaves-its-boundary")]
    [InlineData("text-refined-test-leaves-the-constant-it-excludes")]
    [InlineData("text-constant-leaves-another-constant")]
    [InlineData("text-refined-test-leaves-the-catch-all")]
    [InlineData("text-test-leaves-null-for-the-catch-all")]
    [InlineData("text-unreadable-refinement")]
    [InlineData("text-shape-says-nothing-of-a-constant")]
    [InlineData("text-refined-test-of-an-unknown-leaves-the-constant-it-excludes")]
    [InlineData("text-test-of-an-unknown-leaves-a-constant-of-another-type")]
    [InlineData("text-zero-length-says-nothing-of-the-empty-text")]
    [InlineData("text-at-least-one-says-nothing-of-a-constant")]
    [InlineData("text-lengths-with-a-gap-leave-a-constant")]
    [InlineData("text-lengths-leave-null-for-the-catch-all")]
    [InlineData("text-lengths-leave-the-absence-of-an-optional")]
    [InlineData("text-failed-length-is-unread")]
    [InlineData("text-shorter-suffix-keeps-its-place-beside-a-length")]
    [InlineData("text-shorter-suffix-keeps-its-place-beside-short-lists")]
    public void AnArmSomeValueStillReaches_StaysSilent(string shape)
    {
        var (input, earlier, later) = Arms(shape);
        var finding = PatternAnalyzer.ArmFinding(earlier, later, input, h.Built.Interner);
        Assert.True(finding is null, $"{shape}: {finding?.Number.Value}");
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("optional-every-partition", false)]
    [InlineData("optional-every-partition", true)]
    [InlineData("optional-ulong-beyond-long", false)]
    [InlineData("optional-ulong-beyond-long", true)]
    [InlineData("carrier-refined-constituent-twice", false)]
    [InlineData("carrier-refined-constituent-twice", true)]
    [InlineData("tuple-covered-only-by-arms-together", false)]
    [InlineData("tuple-covered-only-by-arms-together", true)]
    public void TheLaterArmIsReported_UnlessTheArmsCoveringItAreGuarded(string shape, bool guarded)
    {
        var (input, earlier, later) = Arms(shape);
        var arms = earlier.Select((pattern, i) => new SwitchArm(HandBuiltModel.Node(), pattern, guarded ? h.Literal(true) : null, h.Literal(i)))
            .Append(new SwitchArm(HandBuiltModel.Node(41), later, null, h.Literal(9)))
            .ToList();
        var findings = h.Built.Analyze(new PatternAnalyzer(), new SwitchExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(input), arms, h.Int));

        if(guarded || later is CatchAllPattern)
        {
            Assert.Empty(findings);
            return;
        }

        var finding = Assert.Single(findings);
        Assert.Equal("MIST0199", finding.Number.Value);
        Assert.Equal(42, finding.Position().Start.Column);
    }

    private (IMistType Input, Pattern[] Earlier, Pattern Later) Arms(string shape)
    {
        var integer = h.Int;
        var truth = h.Bool;
        var unsigned = h.Built.Type("UInt64");
        var none = h.Built.Type("Void");
        var optional = new UnionType([integer, none]);
        var small = h.Refine(integer, ComparisonKind.LessThan, 10, "Small");
        var big = h.Refine(integer, ComparisonKind.GreaterThan, 100, "Big");
        var carrier = new UnionType([big, small]);
        var animal = HandBuiltModel.Class("Animal");
        var dog = HandBuiltModel.Class("Dog");
        dog.BaseType = animal;
        var positive = h.Refine(h.Double, ComparisonKind.GreaterThan, 0.0, "Positive");
        var color = HandBuiltModel.Enum("Color", integer);
        var pair = h.Built.Interner.GetOrCreateTupleType([truth, truth]);
        var numbers = h.Built.Interner.GetOrCreateTupleType([integer, integer]);

        Pattern any(IMistType type)
        {
            return new CatchAllPattern(HandBuiltModel.Node(), type, null);
        }

        Pattern compare(IMistType type, ComparisonKind kind, object bound)
        {
            return h.Compare(type, kind, bound is ulong value ? h.Literal(value, unsigned) : bound);
        }

        Pattern equal(IMistType type, object bound)
        {
            return compare(type, ComparisonKind.Equal, bound);
        }

        Pattern test(IMistType type, IMistType? constituent = null)
        {
            return new TypeTestPattern(HandBuiltModel.Node(), type, null, constituent,
                RefinementPattern.Compose(type, HandBuiltModel.Node(), refined => refined.Predicate));
        }

        Pattern absent()
        {
            return new TypeTestPattern(HandBuiltModel.Node(), none, null) { TestsAbsence = true };
        }

        Pattern not(IMistType type, Pattern operand)
        {
            return new NegatedPattern(HandBuiltModel.Node(), type, operand);
        }

        TuplePattern tuple(IMistType type, params Pattern[] elements)
        {
            return new TuplePattern(HandBuiltModel.Node(), elements, type, null, null);
        }

        var shallow = h.Built.Interner.GetOrCreateTupleType([pair, truth]);
        var withOptional = h.Built.Interner.GetOrCreateTupleType([optional, truth]);
        var withUnsigned = h.Built.Interner.GetOrCreateTupleType([unsigned, truth]);
        var withColor = h.Built.Interner.GetOrCreateTupleType([color, truth]);
        var optionalUnsigned = new UnionType([unsigned, none]);
        var text = new UnionType([h.String, none]);
        var animals = new UnionType([animal, h.String]);
        var unknown = UnknownType.Instance;
        var filled = HandBuiltRefinements.RefinePattern(h.String, not(h.String, equal(h.String, "")), "NonEmpty");
        var digits = h.Regex("[0-9]+", "Digits");
        var withText = h.Built.Interner.GetOrCreateTupleType([h.String, truth]);

        var size = new Property("Length", integer, new MemberModifiers { IsIntrinsic = true }) { DeclaringType = h.Built.Type("String") };

        ListPattern list(params ListPatternElement[] elements)
        {
            return new ListPattern(HandBuiltModel.Node(), elements, h.String);
        }

        Pattern length(params (ComparisonKind Kind, int Bound)[] bounds)
        {
            return sized(h.String, null, bounds);
        }

        PropertyPattern sized(IMistType type, TypeTestPattern? typeTest, params (ComparisonKind Kind, int Bound)[] bounds)
        {
            return new PropertyPattern(HandBuiltModel.Node(), type, [.. bounds.Select(bound
                => new PropertySubpattern(HandBuiltModel.Node(), "Length", compare(integer, bound.Kind, bound.Bound), integer, new PropertyResult(size, type, [])))], typeTest: typeTest);
        }

        var rest = new ListPatternElement(null, true, null);
        var filledList = list(new ListPatternElement(any(h.Built.Type("Char")), false, h.Built.Type("Char")), rest);
        var zero = length((ComparisonKind.Equal, 0));
        var positiveLength = length((ComparisonKind.GreaterThan, 0));
        var empty = equal(h.String, "");
        var letter = equal(h.String, "a");
        var character = h.Built.Type("Char");
        var wild = new ListPatternElement(any(character), false, character);
        var isA = new ListPatternElement(equal(character, 'a'), false, character);
        var notA = new ListPatternElement(not(character, equal(character, 'a')), false, character);
        var secondLast = list(rest, notA, wild);
        var last = list(isA, rest, notA);
        const ulong sign = 9223372036854775808UL;

        return shape switch
        {
            "optional-every-partition" => (optional, [test(integer), absent()], any(optional)),
            "optional-negation-holds-absence"
                => (optional, [not(optional, compare(optional, ComparisonKind.GreaterThanOrEqual, 0)), compare(optional, ComparisonKind.GreaterThanOrEqual, 0)], any(optional)),
            "optional-reference-partitions" => (text, [test(h.String), absent()], any(text)),
            "optional-ulong-beyond-long"
                => (optionalUnsigned, [compare(optionalUnsigned, ComparisonKind.GreaterThan, sign)], equal(optionalUnsigned, ulong.MaxValue)),
            "optional-partial-overlap" => (optional, [compare(optional, ComparisonKind.GreaterThan, 0)], compare(optional, ComparisonKind.GreaterThanOrEqual, 0)),
            "optional-value-arms-leave-absence"
                => (optional, [compare(optional, ComparisonKind.LessThan, 0), compare(optional, ComparisonKind.GreaterThanOrEqual, 0)], any(optional)),
            "optional-reference-value-unread" => (text, [equal(text, "a"), absent()], any(text)),
            "carrier-constituent-twice" => (animals, [test(h.String, h.String)], test(h.String, h.String)),
            "carrier-refined-constituent-twice" => (carrier, [test(small, small)], test(small, small)),
            "carrier-empty-property-pattern-after-constituent"
                => (carrier, [test(big, big)], new PropertyPattern(HandBuiltModel.Node(), big, [], typeTest: (TypeTestPattern)test(big, big))),
            "carrier-catch-all-after-every-constituent" => (carrier, [test(small, small), test(big, big)], any(carrier)),
            "carrier-other-constituent" => (carrier, [test(small, small)], test(big, big)),
            "carrier-derived-test-covers-part-of-a-constituent" => (animals, [test(dog, animal)], test(animal, animal)),
            "carrier-derived-test-after-its-whole-constituent" => (animals, [test(animal, animal)], test(dog, animal)),
            "tuple-product" => (pair, [tuple(pair, equal(truth, true), any(truth))], tuple(pair, equal(truth, true), equal(truth, false))),
            "tuple-covered-only-by-arms-together"
                => (numbers, [tuple(numbers, compare(integer, ComparisonKind.GreaterThan, 0), any(integer)),
                    tuple(numbers, compare(integer, ComparisonKind.LessThanOrEqual, 0), compare(integer, ComparisonKind.GreaterThan, 5))],
                    tuple(numbers, equal(integer, 0), equal(integer, 7))),
            "tuple-catch-all-after-every-box"
                => (pair, [tuple(pair, equal(truth, true), any(truth)), tuple(pair, equal(truth, false), any(truth))], any(pair)),
            "tuple-type-test-of-the-tuple" => (pair, [test(pair)], tuple(pair, equal(truth, true), equal(truth, true))),
            "tuple-nested"
                => (shallow, [tuple(shallow, tuple(pair, equal(truth, true), any(truth)), any(truth))],
                    tuple(shallow, tuple(pair, equal(truth, true), equal(truth, false)), equal(truth, true))),
            "tuple-optional-element"
                => (withOptional, [tuple(withOptional, absent(), any(truth)), tuple(withOptional, test(integer), any(truth))],
                    tuple(withOptional, any(optional), equal(truth, true))),
            "tuple-ulong-element"
                => (withUnsigned, [tuple(withUnsigned, compare(unsigned, ComparisonKind.GreaterThanOrEqual, sign), any(truth)),
                    tuple(withUnsigned, compare(unsigned, ComparisonKind.LessThan, sign), any(truth))],
                    tuple(withUnsigned, any(unsigned), equal(truth, false))),
            "tuple-negated-box"
                => (pair, [not(pair, tuple(pair, equal(truth, true), equal(truth, true)))], tuple(pair, equal(truth, false), any(truth))),
            "tuple-partial" => (pair, [tuple(pair, equal(truth, true), any(truth))], tuple(pair, equal(truth, false), equal(truth, false))),
            "tuple-gap-between-arms"
                => (numbers, [tuple(numbers, compare(integer, ComparisonKind.GreaterThan, 0), any(integer)),
                    tuple(numbers, compare(integer, ComparisonKind.LessThanOrEqual, 0), compare(integer, ComparisonKind.GreaterThan, 5))],
                    tuple(numbers, equal(integer, 0), equal(integer, 5))),
            "tuple-unreadable-element" => (withColor, [tuple(withColor, equal(color, 0), any(truth))], tuple(withColor, equal(color, 0), equal(truth, true))),
            "tuple-ulong-below-the-sign-boundary"
                => (withUnsigned, [tuple(withUnsigned, compare(unsigned, ComparisonKind.GreaterThanOrEqual, sign), any(truth))],
                    tuple(withUnsigned, equal(unsigned, sign - 1), any(truth))),
            "tuple-negated-box-leaves-its-complement"
                => (pair, [not(pair, tuple(pair, equal(truth, true), equal(truth, true)))], tuple(pair, equal(truth, true), any(truth))),
            "real-refined-test-holds-a-comparison-inside-it" => (h.Double, [test(positive)], compare(h.Double, ComparisonKind.GreaterThan, 1.0)),
            "real-refined-test-leaves-its-boundary" => (h.Double, [test(positive)], compare(h.Double, ComparisonKind.GreaterThanOrEqual, 0.0)),
            "text-test-holds-a-constant" => (h.String, [test(h.String)], equal(h.String, "a")),
            "text-refined-test-holds-a-constant" => (h.String, [test(filled)], equal(h.String, "a")),
            "text-refined-test-holds-a-constant-of-an-optional" => (text, [test(filled)], equal(text, "a")),
            "text-refined-property-test-holds-a-constant"
                => (h.String, [new PropertyPattern(HandBuiltModel.Node(), filled, [], typeTest: (TypeTestPattern)test(filled))], equal(h.String, "a")),
            "text-disjunction-holds-a-constant"
                => (h.String, [new DisjunctionPattern(HandBuiltModel.Node(), h.String, [equal(h.String, "a"), equal(h.String, "b")])], equal(h.String, "b")),
            "text-constant-and-its-negation-hold-everything" => (h.String, [not(h.String, equal(h.String, "a")), equal(h.String, "a")], any(h.String)),
            "text-every-shape-holds-a-constant" => (h.String, [list(rest)], equal(h.String, "a")),
            "text-test-inside-a-tuple-holds-a-constant" => (withText, [tuple(withText, test(filled), any(truth))], tuple(withText, equal(h.String, "a"), equal(truth, true))),
            "text-test-of-an-unknown-holds-a-constant" => (unknown, [test(filled)], equal(unknown, "a")),
            "integer-test-of-an-unknown-holds-a-constant" => (unknown, [test(small)], equal(unknown, 3)),
            "text-refined-test-leaves-the-constant-it-excludes" => (h.String, [test(filled)], equal(h.String, "")),
            "text-constant-leaves-another-constant" => (h.String, [equal(h.String, "a")], equal(h.String, "b")),
            "text-refined-test-leaves-the-catch-all" => (h.String, [test(filled)], any(h.String)),
            "text-test-leaves-null-for-the-catch-all" => (h.String, [test(h.String)], any(h.String)),
            "text-unreadable-refinement" => (h.String, [test(digits)], equal(h.String, "12")),
            "text-shape-says-nothing-of-a-constant" => (h.String, [list(new ListPatternElement(any(h.Built.Type("Char")), false, h.Built.Type("Char")), rest)], equal(h.String, "a")),
            "text-refined-test-of-an-unknown-leaves-the-constant-it-excludes" => (unknown, [test(filled)], equal(unknown, "")),
            "text-test-of-an-unknown-leaves-a-constant-of-another-type" => (unknown, [test(h.String)], equal(unknown, 3)),
            "text-open-list-and-zero-length-hold-the-empty-text" => (h.String, [filledList, zero], empty),
            "text-open-list-and-zero-length-hold-a-constant" => (h.String, [filledList, zero], letter),
            "text-at-least-one-and-zero-length-hold-a-constant" => (h.String, [length((ComparisonKind.GreaterThanOrEqual, 1)), zero], empty),
            "text-above-zero-and-zero-length-hold-a-constant" => (h.String, [positiveLength, zero], empty),
            "text-zero-length-and-open-list-hold-a-constant" => (h.String, [zero, filledList], empty),
            "text-every-length-holds-a-constant" => (h.String, [length((ComparisonKind.GreaterThanOrEqual, 0))], empty),
            "text-typed-lengths-hold-a-constant"
                => (h.String, [sized(h.String, (TypeTestPattern)test(h.String), (ComparisonKind.Equal, 0)), positiveLength], empty),
            "text-repeated-length-holds-its-meet"
                => (h.String, [length((ComparisonKind.GreaterThanOrEqual, 0), (ComparisonKind.LessThan, 9)), length((ComparisonKind.GreaterThanOrEqual, 9))], letter),
            "text-lengths-hold-a-constant-of-an-optional" => (text, [positiveLength, zero], equal(text, "a")),
            "text-lengths-inside-a-tuple-hold-a-constant"
                => (withText, [tuple(withText, positiveLength, any(truth)), tuple(withText, zero, any(truth))], tuple(withText, letter, equal(truth, true))),
            "text-zero-length-says-nothing-of-the-empty-text" => (h.String, [zero], empty),
            "text-at-least-one-says-nothing-of-a-constant" => (h.String, [length((ComparisonKind.GreaterThanOrEqual, 1))], letter),
            "text-lengths-with-a-gap-leave-a-constant" => (h.String, [zero, length((ComparisonKind.GreaterThanOrEqual, 2))], letter),
            "text-lengths-leave-null-for-the-catch-all" => (h.String, [filledList, zero], any(h.String)),
            "text-lengths-leave-the-absence-of-an-optional" => (text, [filledList, zero], absent()),
            "text-failed-length-is-unread"
                => (h.String, [filledList, new PropertyPattern(HandBuiltModel.Node(), h.String,
                    [new PropertySubpattern(HandBuiltModel.Node(), "Length", equal(integer, 0), integer, new PropertyResult(size, h.String, [])) { IsMemberFailed = true }])], empty),
            "text-shorter-suffix-keeps-its-place-beside-a-length" => (h.String, [secondLast, length((ComparisonKind.LessThan, 3))], last),
            "text-shorter-suffix-keeps-its-place-beside-short-lists"
                => (h.String, [secondLast, list(), list(wild), list(wild, wild), list(wild, wild, wild)], last),
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };
    }
}