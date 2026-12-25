// Tier 1: finite missing cases, product witnesses and unbounded constant-only switches are judged directly.

using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

public sealed class ExhaustivenessRefusalTests
{
    [Theory]
    [Trait("Tier", "1")]
    [InlineData("bool-missing-a-value", "false")]
    [InlineData("class-with-only-a-derived-type-arm", "_")]
    [InlineData("enum-missing-a-variant", "Blue")]
    [InlineData("int-constants-only", "0, 3")]
    [InlineData("int-empty-conjunction", "0")]
    [InlineData("int-empty-disjunction-in-a-conjunction", "0")]
    [InlineData("int-negated-catch-all", "0")]
    [InlineData("negated-bool-leaves-its-value", "true")]
    [InlineData("nested-tuple-missing-a-cell", "((false, false), false)")]
    [InlineData("only-a-guarded-catch-all", "_")]
    [InlineData("only-constants-over-an-unbounded-type", "_")]
    [InlineData("optional-bool-covered-only-by-values", "void")]
    [InlineData("optional-string-covered-only-by-constants", "string, void")]
    [InlineData("tuple-cell-reached-only-through-a-guard", "(false, false)")]
    [InlineData("tuple-of-a-union-missing-a-combination", "(string, false)")]
    [InlineData("tuple-of-a-union-with-a-bounded-constituent", "(int, _)")]
    [InlineData("tuple-of-a-union-with-one-constituent-arm", "(string, _)")]
    [InlineData("tuple-of-an-optional-missing-its-absence", "(void, _)")]
    [InlineData("tuple-of-bools-missing-a-cell", "(false, false)")]
    [InlineData("tuple-of-enums-missing-a-cell", "(Blue, Blue)")]
    [InlineData("tuple-of-ints-with-a-gap", "(0, _)")]
    [InlineData("tuple-with-an-enum-type-test", "(Red, false), (Green, false), (Blue, false)")]
    [InlineData("tuple-with-only-guarded-arms", "(false, _), (true, _)")]
    [InlineData("tuple-with-only-a-derived-type-element", "(_, _)")]
    [InlineData("union-constituent-partially-covered-by-a-constant", "int")]
    [InlineData("union-constituent-reached-only-through-a-guard", "int")]
    [InlineData("union-constituent-tested-and-bounded", "int")]
    [InlineData("union-covered-only-by-a-bounded-test", "int, string")]
    [InlineData("union-missing-a-constituent", "string")]
    [InlineData("union-missing-a-refined-constituent", "Big")]
    [InlineData("unknown-with-a-type-arm-and-a-constant", "_")]
    [InlineData("unknown-with-only-type-arms", "_")]
    public void MissingCaseKeepsItsDiagnosticAndNamesAWitness(string caseName, string witnesses)
    {
        var expression = Switch(caseName);
        var finding = ExhaustivenessAnalyzer.Finding(expression);
        Assert.Equal("MIST0148", finding?.Number.Value);
        Assert.Equal(Mist.Common.Diagnostics.DiagnosticSeverity.Warning, finding?.DefaultSeverity);
        Assert.Equal(witnesses, string.Join(", ", ExhaustivenessAnalyzer.Missing(expression)!));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("bool-missing-a-value")]
    [InlineData("class-with-only-a-derived-type-arm")]
    [InlineData("enum-missing-a-variant")]
    [InlineData("int-constants-only")]
    [InlineData("nested-tuple-missing-a-cell")]
    [InlineData("only-a-guarded-catch-all")]
    [InlineData("only-constants-over-an-unbounded-type")]
    [InlineData("optional-bool-covered-only-by-values")]
    [InlineData("tuple-of-a-union-with-one-constituent-arm")]
    [InlineData("tuple-of-bools-missing-a-cell")]
    [InlineData("tuple-of-ints-with-a-gap")]
    [InlineData("union-missing-a-constituent")]
    [InlineData("unknown-with-only-type-arms")]
    public void UnguardedCatchAllCompletesEachSwitch(string caseName)
    {
        var input = Switch(caseName);
        var catchAll = new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), input.Scrutinee.Type, null), null, input.Scrutinee);
        var complete = new SwitchExpression(input.Node, input.Scrutinee, [.. input.Arms, catchAll], input.Type);
        Assert.Null(ExhaustivenessAnalyzer.Finding(complete));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("class-with-a-base-type-arm")]
    [InlineData("class-with-a-derived-type-arm-and-a-property-arm")]
    [InlineData("class-with-an-arm-for-a-type-not-beneath-it")]
    [InlineData("class-with-refined-type-arms")]
    [InlineData("int-negated-symbolic-bound")]
    [InlineData("int-symbolic-bound-in-a-conjunction")]
    [InlineData("int-symbolic-bound-in-a-disjunction")]
    [InlineData("int-symbolic-disjunction-in-a-conjunction")]
    [InlineData("nested-tuple-fully-covered")]
    [InlineData("optional-bool-with-a-void-arm")]
    [InlineData("optional-bool-with-void-in-a-disjunction")]
    [InlineData("relational-partition-of-an-int")]
    [InlineData("tuple-cell-covered-by-a-later-unguarded-arm")]
    [InlineData("tuple-of-a-union-with-a-constant-element")]
    [InlineData("tuple-of-a-union-with-every-combination")]
    [InlineData("tuple-of-a-union-with-every-constituent")]
    [InlineData("tuple-of-all-catch-alls")]
    [InlineData("tuple-of-an-enum-and-a-bool")]
    [InlineData("tuple-of-an-optional-partitioned-by-its-values")]
    [InlineData("tuple-of-bindings")]
    [InlineData("tuple-of-bools-fully-enumerated")]
    [InlineData("tuple-partition-of-relational-arms")]
    [InlineData("tuple-with-a-relational-enum-element")]
    [InlineData("tuple-with-an-unreadable-element")]
    [InlineData("union-constituent-covered-after-its-guarded-arm")]
    [InlineData("union-constituent-partitioned-by-relational-arms")]
    [InlineData("union-constituent-tested-and-bound")]
    [InlineData("union-of-refined-constituents-each-tested")]
    [InlineData("optional-refinement-and-its-absence")]
    public void ACoveringOrUnreadableArmSetIsNotReported(string caseName)
    {
        Assert.Null(ExhaustivenessAnalyzer.Finding(Switch(caseName)));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ATupleSlotTestLeavesTheRestOfItsUnionConstituentUncovered()
    {
        var slots = new HandBuiltSlots();
        var interner = slots.Refinements.Built.Interner;
        var ring = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "Capacity", slots.Int);
        var capture = slots.Capture(new LocalVariable("m", slots.Int), slots.Int);
        var constituent = interner.GetOrCreateTupleType([slots.Closed(ring, capture.Value), slots.Int]);
        var tested = interner.GetOrCreateTupleType([slots.Closed(ring, slots.Literal(5)), slots.Int]);
        var text = slots.Refinements.String;
        var union = interner.GetOrCreateUnionType([constituent, tested, text]);
        var node = HandBuiltModel.Node();
        var tuple = new TypeTestPattern(node, tested, null, tested) { TupleSlotConstituents = [constituent, tested] };
        var switched = new SwitchExpression(node, HandBuiltRefinements.Local(union),
        [
            new SwitchArm(node, tuple, null, slots.Refinements.Literal(1L)),
            new SwitchArm(node, new TypeTestPattern(node, text, null, text), null, slots.Refinements.Literal(2L)),
        ], slots.Int);

        Assert.Equal(["(Ring<m>, int)"], ExhaustivenessAnalyzer.Missing(switched));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void ABaseArmCoversDerivedEntriesWhileARefinementLeavesWiderCases(bool includesDisjoint, bool testsRefinement)
    {
        var parent = HandBuiltModel.Class("Parent");
        var child = HandBuiltModel.Class("Child", parent);
        var proven = HandBuiltModel.Refined(parent, "ProvenParent");
        var other = HandBuiltModel.Class("Other");
        var union = new UnionType(includesDisjoint ? [parent, child, proven, other] : [parent, child, proven]);
        var node = HandBuiltModel.Node();
        var result = HandBuiltModel.Literal(parent);
        var tested = testsRefinement ? (IMistType)proven : parent;
        var arm = new SwitchArm(node, new TypeTestPattern(node, tested, null, tested, testsRefinement ? proven.Predicate : null), null, result);
        var expression = new SwitchExpression(node, HandBuiltModel.Literal(union), [arm], result.Type);

        var expected = new List<string>();
        if(testsRefinement)
        {
            expected.AddRange(["Parent", "Child"]);
        }

        if(includesDisjoint)
        {
            expected.Add("Other");
        }

        Assert.Equal(expected, ExhaustivenessAnalyzer.Missing(expression));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false)]
    [InlineData(true)]
    public void APayloadUnionArmCoversEachConstituentItNames(bool withErrorArm)
    {
        var model = new HandBuiltModel();
        var integer = model.Type("Int32");
        var text = model.Type("String");
        var absent = model.Type("Void");
        var value = new UnionType([integer, text, absent]);
        var optional = new UnionType([integer, absent]);
        var node = HandBuiltModel.Node();
        var result = HandBuiltModel.Literal(integer, 0L);
        List<SwitchArm> arms = [new SwitchArm(node, new TypeTestPattern(node, optional, null, optional) { UnionInput = value }, null, result)];
        if(withErrorArm)
        {
            arms.Add(new SwitchArm(node, new TypeTestPattern(node, text, null, text) { UnionInput = value }, null, result));
        }

        var expression = new SwitchExpression(node, HandBuiltModel.Literal(value), arms, result.Type);

        Assert.Equal(withErrorArm ? [] : ["string"], ExhaustivenessAnalyzer.Missing(expression));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false)]
    [InlineData(true)]
    public void AnAbstractArmCoversOnlyConstituentsThatConform(bool extendsTested)
    {
        var first = new AbstractType("IA", "Probe", null, null, null);
        var second = new AbstractType("IB", "Probe", null, null, null);
        if(extendsTested)
        {
            second.BaseAbstractTypes.Add(first);
        }

        var union = new UnionType([first, second]);
        var node = HandBuiltModel.Node();
        var result = HandBuiltModel.Literal(new HandBuiltModel().Type("Boolean"), true);
        var arm = new SwitchArm(node, new TypeTestPattern(node, first, null, first), null, result);
        var expression = new SwitchExpression(node, HandBuiltModel.Literal(union), [arm], result.Type);

        Assert.Equal(extendsTested ? [] : ["IB"], ExhaustivenessAnalyzer.Missing(expression));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false)]
    [InlineData(true)]
    public void AnUnsizedArmCoversSizedArraysWhileASizedArmOnlyCoversItsLength(bool testsSized)
    {
        var model = new HandBuiltModel();
        var array = model.Type("Array<,>");
        var integer = model.Type("Int32");
        var unsized = new ConstructedType(array, [integer, new UnknownValueType(integer)]);
        var sized = new ConstructedType(array, [integer, new LiftedType(integer, 3)]);
        var tested = testsSized ? sized : unsized;
        var node = HandBuiltModel.Node();
        var result = HandBuiltModel.Literal(integer, 0L);
        var arm = new SwitchArm(node, new TypeTestPattern(node, tested, null, tested), null, result);
        var expression = new SwitchExpression(node, HandBuiltModel.Literal(new UnionType([unsized, sized])), [arm], result.Type);

        Assert.Equal(testsSized ? ["int[]"] : Array.Empty<string>(), ExhaustivenessAnalyzer.Missing(expression));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AnAbstractArmCanMatchAcrossEntriesWhoseRuntimeTypesMayConform()
    {
        var tested = new AbstractType("Tested", "Probe", null, null, null);
        var otherAbstract = new AbstractType("Other", "Probe", null, null, null);
        var open = HandBuiltModel.Class("Open");
        var closed = HandBuiltModel.Class("Closed");
        closed.Modifiers = new MemberModifiers { IsSealed = true };

        Assert.True(PatternAnalyzer.HeldValueMightMatch(otherAbstract, tested));
        Assert.True(PatternAnalyzer.HeldValueMightMatch(open, tested));
        Assert.False(PatternAnalyzer.HeldValueMightMatch(closed, tested));

        closed.BaseAbstractTypes.Add(tested);
        Assert.True(PatternAnalyzer.HeldValueMightMatch(closed, tested));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("bool-missing-a-value", "false")]
    [InlineData("optional-bool-covered-only-by-values", "void")]
    [InlineData("tuple-of-bools-missing-a-cell", "(false, false)")]
    public void ReportsTheSwitchSiteAndNamesTheMissingValue(string caseName, string witness)
    {
        var input = Switch(caseName);
        var diagnostics = new HandBuiltModel().Analyze(new ExhaustivenessAnalyzer(), input);
        var finding = Assert.Single(diagnostics);
        Assert.Equal("MIST0148", finding.Number.Value);
        Assert.Equal(31, finding.Position().Start.Column);
        Assert.Contains(witness, finding.Message, StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("SByte", -128L, 127L, "-128", "127")]
    [InlineData("Byte", 0L, 255L, "0", "255")]
    [InlineData("Int16", -32768L, 32767L, "-32768", "32767")]
    [InlineData("UInt16", 0L, 65535L, "0", "65535")]
    [InlineData("Int32", -2147483648L, 2147483647L, "-2147483648", "2147483647")]
    [InlineData("UInt32", 0L, 4294967295L, "0", "4294967295")]
    [InlineData("Int64", long.MinValue, long.MaxValue, "-9223372036854775808", "9223372036854775807")]
    [InlineData("Char", 0L, 65535L, "'\\u0000'", "'\\uFFFF'")]
    public void AnIntegralScrutineeRangesOverExactlyItsTypesValues(string typeName, long min, long max, string minWitness, string maxWitness)
    {
        var model = new HandBuiltModel();
        var type = model.Type(typeName);
        var clr = Type.GetType($"System.{typeName}", throwOnError: true)!;

        string witnesses(ComparisonKind kind, long bound)
        {
            var pattern = new ComparisonPattern(HandBuiltModel.Node(), type, kind,
                HandBuiltModel.Literal(type, Convert.ChangeType(bound, clr, System.Globalization.CultureInfo.InvariantCulture)));
            var arms = new[] { new SwitchArm(HandBuiltModel.Node(), pattern, null, HandBuiltModel.Literal(type, bound)) };
            var expression = new SwitchExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(type), arms, type);
            return ExhaustivenessAnalyzer.Missing(expression) is { } missing ? string.Join(", ", missing) : "no verdict";
        }

        Assert.Equal("", witnesses(ComparisonKind.GreaterThanOrEqual, min));
        Assert.Equal("", witnesses(ComparisonKind.LessThanOrEqual, max));
        Assert.Equal(minWitness, witnesses(ComparisonKind.GreaterThan, min));
        Assert.Equal(maxWitness, witnesses(ComparisonKind.LessThan, max));
    }

    private static SwitchExpression Switch(string caseName)
    {
        var model = new HandBuiltModel();
        var boolean = model.Type("Boolean");
        var integer = model.Type("Int32");
        var text = model.Type("String");
        var nothing = model.Type("Void");
        var color = HandBuiltModel.Enum("Color", integer);
        color.MembersList.AddRange([new EnumMember("Red", false, null), new EnumMember("Green", false, null), new EnumMember("Blue", false, null)]);
        var union = model.Interner.GetOrCreateUnionType([integer, text]);
        var small = HandBuiltRefinements.RefinePattern(integer, new ComparisonPattern(HandBuiltModel.Node(), integer, ComparisonKind.LessThan, HandBuiltModel.Literal(integer, 10L)), "Small");
        var big = HandBuiltRefinements.RefinePattern(integer, new ComparisonPattern(HandBuiltModel.Node(), integer, ComparisonKind.GreaterThan, HandBuiltModel.Literal(integer, 100L)), "Big");
        var refinedUnion = model.Interner.GetOrCreateUnionType([small, big]);
        var optionalSmall = model.Interner.GetOrCreateUnionType([small, nothing]);
        var optionalBool = model.Interner.GetOrCreateUnionType([boolean, nothing]);
        var optionalText = model.Interner.GetOrCreateUnionType([text, nothing]);
        var bools = model.Interner.GetOrCreateTupleType([boolean, boolean]);
        var colors = model.Interner.GetOrCreateTupleType([color, color]);
        var ints = model.Interner.GetOrCreateTupleType([integer, integer]);
        var mixed = model.Interner.GetOrCreateTupleType([color, boolean]);
        var nested = model.Interner.GetOrCreateTupleType([bools, boolean]);
        var animal = HandBuiltModel.Class("Animal");
        var dog = HandBuiltModel.Class("Dog", animal);
        var tame = HandBuiltModel.Refined(animal, "Tame");
        var pets = model.Interner.GetOrCreateTupleType([animal, boolean]);
        var sides = model.Interner.GetOrCreateTupleType([union, boolean]);
        var flags = model.Interner.GetOrCreateTupleType([optionalBool, boolean]);
        var guard = HandBuiltModel.Literal(boolean, true);
        IMistType input;
        IReadOnlyList<SwitchArm> arms;

        SwitchArm arm(Pattern pattern, Expression? guard = null)
        {
            return new SwitchArm(HandBuiltModel.Node(), pattern, guard, HandBuiltModel.Literal(text, "result"));
        }

        ComparisonPattern constant(IMistType type, object value)
        {
            return new ComparisonPattern(HandBuiltModel.Node(), type, ComparisonKind.Equal, HandBuiltModel.Literal(type, value));
        }

        ComparisonPattern compare(ComparisonKind kind, long value)
        {
            return new ComparisonPattern(HandBuiltModel.Node(), integer, kind, HandBuiltModel.Literal(integer, value));
        }

        ComparisonPattern variant(string name, ComparisonKind kind = ComparisonKind.Equal)
        {
            return new ComparisonPattern(HandBuiltModel.Node(), color, kind, new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(color), name, color));
        }

        ComparisonPattern aboveFloor()
        {
            return new ComparisonPattern(HandBuiltModel.Node(), integer, ComparisonKind.GreaterThan, new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("floor", integer)));
        }

        SwitchArm positive()
        {
            return arm(compare(ComparisonKind.GreaterThan, 0));
        }

        CatchAllPattern any(IMistType type, string? binding = null)
        {
            return new CatchAllPattern(HandBuiltModel.Node(), type, binding is null ? null : new LocalVariable(binding, type));
        }

        TuplePattern tuple(IMistType type, params Pattern[] elements)
        {
            return new TuplePattern(HandBuiltModel.Node(), elements, type, null, null);
        }

        TypeTestPattern held(IMistType constituent)
        {
            return new TypeTestPattern(HandBuiltModel.Node(), constituent, null, constituent) { UnionInput = (UnionType)union };
        }

        ConjunctionPattern bounded()
        {
            return new ConjunctionPattern(HandBuiltModel.Node(), integer, [new TypeTestPattern(HandBuiltModel.Node(), integer, null, integer), compare(ComparisonKind.GreaterThan, 100)]) { UnionInput = (UnionType)union };
        }

        TypeTestPattern absent()
        {
            return new TypeTestPattern(HandBuiltModel.Node(), nothing, null) { TestsAbsence = true };
        }

        switch(caseName)
        {
            case "bool-missing-a-value":
                input = boolean;
                arms = [arm(constant(boolean, true))];
                break;
            case "negated-bool-leaves-its-value":
                input = boolean;
                arms = [arm(new NegatedPattern(HandBuiltModel.Node(), boolean, constant(boolean, true)))];
                break;
            case "class-with-only-a-derived-type-arm":
                input = animal;
                arms = [arm(new TypeTestPattern(HandBuiltModel.Node(), dog, new LocalVariable("d", dog)))];
                break;
            case "class-with-a-base-type-arm":
                input = dog;
                arms = [arm(new TypeTestPattern(HandBuiltModel.Node(), animal, new LocalVariable("a", animal)))];
                break;
            case "class-with-a-derived-type-arm-and-a-property-arm":
                input = animal;
                arms = [arm(new TypeTestPattern(HandBuiltModel.Node(), dog, null)), arm(new PropertyPattern(HandBuiltModel.Node(), animal, []))];
                break;
            case "class-with-an-arm-for-a-type-not-beneath-it":
                input = animal;
                arms = [arm(new TypeTestPattern(HandBuiltModel.Node(), text, null))];
                break;
            case "class-with-refined-type-arms":
                input = animal;
                arms = [arm(new TypeTestPattern(HandBuiltModel.Node(), tame, null, refinement: tame.Predicate))];
                break;
            case "tuple-with-only-a-derived-type-element":
                input = pets;
                arms = [arm(tuple(pets, new TypeTestPattern(HandBuiltModel.Node(), dog, null), any(boolean)))];
                break;
            case "unknown-with-only-type-arms":
                input = UnknownType.Instance;
                arms = [arm(new TypeTestPattern(HandBuiltModel.Node(), integer, null)), arm(new TypeTestPattern(HandBuiltModel.Node(), text, null))];
                break;
            case "unknown-with-a-type-arm-and-a-constant":
                input = UnknownType.Instance;
                arms = [arm(new TypeTestPattern(HandBuiltModel.Node(), integer, null)), arm(constant(UnknownType.Instance, "a"))];
                break;
            case "enum-missing-a-variant":
                input = color;
                arms = [arm(variant("Red")), arm(variant("Green"))];
                break;
            case "only-a-guarded-catch-all":
                input = integer;
                arms = [arm(any(integer), guard)];
                break;
            case "int-constants-only":
                input = integer;
                arms = [arm(constant(integer, 1L)), arm(constant(integer, 2L))];
                break;
            case "int-negated-symbolic-bound":
                input = integer;
                arms = [positive(), arm(new NegatedPattern(HandBuiltModel.Node(), integer, aboveFloor()))];
                break;
            case "int-symbolic-bound-in-a-conjunction":
                input = integer;
                arms = [positive(), arm(new ConjunctionPattern(HandBuiltModel.Node(), integer, [compare(ComparisonKind.LessThanOrEqual, 0), aboveFloor()]))];
                break;
            case "int-symbolic-bound-in-a-disjunction":
                input = integer;
                arms = [positive(), arm(new DisjunctionPattern(HandBuiltModel.Node(), integer, [constant(integer, 0L), aboveFloor()]))];
                break;
            case "int-symbolic-disjunction-in-a-conjunction":
                input = integer;
                arms = [positive(), arm(new ConjunctionPattern(HandBuiltModel.Node(), integer, [new DisjunctionPattern(HandBuiltModel.Node(), integer, [constant(integer, 0L), aboveFloor()]), compare(ComparisonKind.LessThanOrEqual, 0)]))];
                break;
            case "int-empty-disjunction-in-a-conjunction":
                input = integer;
                arms = [positive(), arm(new ConjunctionPattern(HandBuiltModel.Node(), integer, [new DisjunctionPattern(HandBuiltModel.Node(), integer, [new NegatedPattern(HandBuiltModel.Node(), integer, any(integer)), new NegatedPattern(HandBuiltModel.Node(), integer, any(integer))]), compare(ComparisonKind.LessThanOrEqual, 0)]))];
                break;
            case "int-negated-catch-all":
                input = integer;
                arms = [positive(), arm(new NegatedPattern(HandBuiltModel.Node(), integer, any(integer)))];
                break;
            case "int-empty-conjunction":
                input = integer;
                arms = [positive(), arm(new ConjunctionPattern(HandBuiltModel.Node(), integer, [compare(ComparisonKind.GreaterThan, 10), compare(ComparisonKind.LessThan, 3)]))];
                break;
            case "relational-partition-of-an-int":
                input = integer;
                arms = [arm(compare(ComparisonKind.LessThan, 0)), arm(constant(integer, 0L)), arm(compare(ComparisonKind.GreaterThan, 0))];
                break;
            case "only-constants-over-an-unbounded-type":
                input = text;
                arms = [arm(constant(text, "a")), arm(constant(text, "b"))];
                break;
            case "union-missing-a-constituent":
                input = union;
                arms = [arm(new TypeTestPattern(HandBuiltModel.Node(), integer, null, integer))];
                break;
            case "union-constituent-reached-only-through-a-guard":
                input = union;
                arms = [arm(new TypeTestPattern(HandBuiltModel.Node(), integer, null, integer), guard), arm(new TypeTestPattern(HandBuiltModel.Node(), text, null, text))];
                break;
            case "union-constituent-covered-after-its-guarded-arm":
                input = union;
                arms =
                [
                    arm(new TypeTestPattern(HandBuiltModel.Node(), integer, null, integer), guard),
                    arm(new TypeTestPattern(HandBuiltModel.Node(), integer, null, integer)),
                    arm(new TypeTestPattern(HandBuiltModel.Node(), text, null, text)),
                ];
                break;
            case "union-covered-only-by-a-bounded-test":
                input = union;
                arms = [arm(bounded())];
                break;
            case "union-constituent-tested-and-bounded":
                input = union;
                arms = [arm(bounded()), arm(new TypeTestPattern(HandBuiltModel.Node(), text, null, text))];
                break;
            case "union-constituent-tested-and-bound":
                input = union;
                arms =
                [
                    arm(new ConjunctionPattern(HandBuiltModel.Node(), integer, [new TypeTestPattern(HandBuiltModel.Node(), integer, null, integer), any(integer, "n")]) { UnionInput = (UnionType)union }),
                    arm(new TypeTestPattern(HandBuiltModel.Node(), text, null, text)),
                ];
                break;
            case "union-constituent-partitioned-by-relational-arms":
                input = union;
                arms =
                [
                    arm(new ComparisonPattern(HandBuiltModel.Node(), union, ComparisonKind.LessThan, HandBuiltModel.Literal(integer, 0L))),
                    arm(new ComparisonPattern(HandBuiltModel.Node(), union, ComparisonKind.GreaterThanOrEqual, HandBuiltModel.Literal(integer, 0L))),
                    arm(new TypeTestPattern(HandBuiltModel.Node(), text, null, text)),
                ];
                break;
            case "union-missing-a-refined-constituent":
                input = refinedUnion;
                arms = [arm(new TypeTestPattern(HandBuiltModel.Node(), small, null, small, small.Predicate))];
                break;
            case "union-of-refined-constituents-each-tested":
                input = refinedUnion;
                arms = [arm(new TypeTestPattern(HandBuiltModel.Node(), small, null, small, small.Predicate)), arm(new TypeTestPattern(HandBuiltModel.Node(), big, null, big, big.Predicate))];
                break;
            case "optional-refinement-and-its-absence":
                input = optionalSmall;
                arms = [arm(new TypeTestPattern(HandBuiltModel.Node(), small, null, refinement: small.Predicate)), arm(absent())];
                break;
            case "union-constituent-partially-covered-by-a-constant":
                input = union;
                arms = [arm(constant(union, 3L)), arm(new TypeTestPattern(HandBuiltModel.Node(), text, null, text))];
                break;
            case "optional-bool-covered-only-by-values":
                input = optionalBool;
                arms = [arm(constant(optionalBool, true)), arm(constant(optionalBool, false))];
                break;
            case "optional-bool-with-a-void-arm":
                input = optionalBool;
                arms = [arm(constant(optionalBool, true)), arm(constant(optionalBool, false)), arm(absent())];
                break;
            case "optional-bool-with-void-in-a-disjunction":
                input = optionalBool;
                arms = [arm(new DisjunctionPattern(HandBuiltModel.Node(), optionalBool, [constant(optionalBool, true), absent()])), arm(constant(optionalBool, false))];
                break;
            case "optional-string-covered-only-by-constants":
                input = optionalText;
                arms = [arm(constant(optionalText, "a")), arm(constant(optionalText, "b"))];
                break;
            case "tuple-of-a-union-with-one-constituent-arm":
                input = sides;
                arms = [arm(tuple(sides, held(integer), any(boolean)))];
                break;
            case "tuple-of-a-union-missing-a-combination":
                input = sides;
                arms = [arm(tuple(sides, held(integer), any(boolean))), arm(tuple(sides, held(text), constant(boolean, true)))];
                break;
            case "tuple-of-a-union-with-a-bounded-constituent":
                input = sides;
                arms = [arm(tuple(sides, bounded(), any(boolean))), arm(tuple(sides, held(text), any(boolean)))];
                break;
            case "tuple-of-a-union-with-every-constituent":
                input = sides;
                arms = [arm(tuple(sides, held(integer), any(boolean))), arm(tuple(sides, held(text), any(boolean)))];
                break;
            case "tuple-of-a-union-with-every-combination":
                input = sides;
                arms =
                [
                    arm(tuple(sides, held(integer), any(boolean))),
                    arm(tuple(sides, held(text), constant(boolean, true))),
                    arm(tuple(sides, held(text), constant(boolean, false))),
                ];
                break;
            case "tuple-of-a-union-with-a-constant-element":
                input = sides;
                arms = [arm(tuple(sides, held(integer), any(boolean))), arm(tuple(sides, constant(union, "a"), any(boolean)))];
                break;
            case "tuple-of-an-optional-missing-its-absence":
                input = flags;
                arms = [arm(tuple(flags, constant(optionalBool, true), any(boolean))), arm(tuple(flags, constant(optionalBool, false), any(boolean)))];
                break;
            case "tuple-of-an-optional-partitioned-by-its-values":
                input = flags;
                arms =
                [
                    arm(tuple(flags, constant(optionalBool, true), any(boolean))),
                    arm(tuple(flags, new DisjunctionPattern(HandBuiltModel.Node(), optionalBool, [constant(optionalBool, false), absent()]), any(boolean))),
                ];
                break;
            case "tuple-of-bools-missing-a-cell":
                input = bools;
                arms = [arm(tuple(bools, constant(boolean, true), any(boolean))), arm(tuple(bools, constant(boolean, false), constant(boolean, true)))];
                break;
            case "tuple-of-bools-fully-enumerated":
                input = bools;
                arms =
                [
                    arm(tuple(bools, constant(boolean, true), any(boolean))),
                    arm(tuple(bools, constant(boolean, false), constant(boolean, true))),
                    arm(tuple(bools, constant(boolean, false), constant(boolean, false))),
                ];
                break;
            case "tuple-cell-reached-only-through-a-guard":
                input = bools;
                arms =
                [
                    arm(tuple(bools, constant(boolean, true), any(boolean))),
                    arm(tuple(bools, constant(boolean, false), constant(boolean, true))),
                    arm(tuple(bools, constant(boolean, false), constant(boolean, false)), guard),
                ];
                break;
            case "tuple-cell-covered-by-a-later-unguarded-arm":
                input = bools;
                arms =
                [
                    arm(tuple(bools, constant(boolean, true), any(boolean))),
                    arm(tuple(bools, constant(boolean, false), any(boolean, "q")), guard),
                    arm(tuple(bools, constant(boolean, false), constant(boolean, false))),
                    arm(tuple(bools, constant(boolean, false), constant(boolean, true))),
                ];
                break;
            case "tuple-with-only-guarded-arms":
                input = bools;
                arms = [arm(tuple(bools, any(boolean, "a"), any(boolean, "b")), guard)];
                break;
            case "tuple-of-all-catch-alls":
                input = bools;
                arms = [arm(tuple(bools, any(boolean), any(boolean)))];
                break;
            case "tuple-of-bindings":
                input = bools;
                arms = [arm(tuple(bools, any(boolean, "a"), any(boolean, "b")))];
                break;
            case "tuple-with-an-unreadable-element":
                input = bools;
                arms = [arm(tuple(bools, constant(boolean, true), any(boolean))), arm(tuple(bools, new PropertyPattern(HandBuiltModel.Node(), boolean, []), any(boolean)))];
                break;
            case "tuple-of-enums-missing-a-cell":
                input = colors;
                arms =
                [
                    arm(tuple(colors, variant("Red"), any(color))),
                    arm(tuple(colors, variant("Green"), any(color))),
                    arm(tuple(colors, variant("Blue"), variant("Red"))),
                    arm(tuple(colors, variant("Blue"), variant("Green"))),
                ];
                break;
            case "tuple-with-a-relational-enum-element":
                input = colors;
                arms = [arm(tuple(colors, variant("Red", ComparisonKind.GreaterThan), any(color)))];
                break;
            case "tuple-with-an-enum-type-test":
                input = mixed;
                arms = [arm(tuple(mixed, new TypeTestPattern(HandBuiltModel.Node(), color, new LocalVariable("c", color)), constant(boolean, true)))];
                break;
            case "tuple-of-an-enum-and-a-bool":
                input = mixed;
                arms =
                [
                    arm(tuple(mixed, variant("Red"), any(boolean))),
                    arm(tuple(mixed, variant("Green"), any(boolean))),
                    arm(tuple(mixed, variant("Blue"), constant(boolean, true))),
                    arm(tuple(mixed, variant("Blue"), constant(boolean, false))),
                ];
                break;
            case "tuple-of-ints-with-a-gap":
                input = ints;
                arms = [arm(tuple(ints, compare(ComparisonKind.LessThan, 0), any(integer))), arm(tuple(ints, compare(ComparisonKind.GreaterThan, 0), any(integer)))];
                break;
            case "tuple-partition-of-relational-arms":
                input = ints;
                arms =
                [
                    arm(tuple(ints, constant(integer, 0L), constant(integer, 0L))),
                    arm(tuple(ints, compare(ComparisonKind.GreaterThan, 0), compare(ComparisonKind.GreaterThan, 0))),
                    arm(tuple(ints, compare(ComparisonKind.LessThan, 0), compare(ComparisonKind.GreaterThan, 0))),
                    arm(tuple(ints, compare(ComparisonKind.LessThan, 0), compare(ComparisonKind.LessThan, 0))),
                    arm(tuple(ints, compare(ComparisonKind.GreaterThan, 0), compare(ComparisonKind.LessThan, 0))),
                    arm(tuple(ints, constant(integer, 0L), any(integer))),
                    arm(tuple(ints, any(integer), constant(integer, 0L))),
                ];
                break;
            case "nested-tuple-missing-a-cell":
                input = nested;
                arms =
                [
                    arm(tuple(nested, tuple(bools, constant(boolean, true), any(boolean)), any(boolean))),
                    arm(tuple(nested, tuple(bools, constant(boolean, false), constant(boolean, true)), any(boolean))),
                    arm(tuple(nested, tuple(bools, constant(boolean, false), constant(boolean, false)), constant(boolean, true))),
                ];
                break;
            case "nested-tuple-fully-covered":
                input = nested;
                arms =
                [
                    arm(tuple(nested, tuple(bools, constant(boolean, true), any(boolean)), any(boolean))),
                    arm(tuple(nested, tuple(bools, constant(boolean, false), constant(boolean, true)), any(boolean))),
                    arm(tuple(nested, tuple(bools, constant(boolean, false), constant(boolean, false)), any(boolean))),
                ];
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(caseName));
        }

        return new SwitchExpression(HandBuiltModel.Node(30), HandBuiltModel.Literal(input), arms, text);
    }
}