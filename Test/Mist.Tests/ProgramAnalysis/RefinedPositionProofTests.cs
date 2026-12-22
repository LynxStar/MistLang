using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class RefinedPositionProofTests
{
    [Theory]
    [InlineData("violating literal", "MIST0271")]
    [InlineData("unproven parameter", "MIST0272")]
    [InlineData("admitted literal", null)]
    [InlineData("refined parameter", null)]
    [InlineData("unrefined return", null)]
    public void AnExpressionLambdaResultMeetsItsRefinedReturnType(string result, string? expected)
    {
        var h = new HandBuiltRefinements();
        var positive = h.Refine(h.Int, ComparisonKind.GreaterThan, 0L, "Pos");
        var parameter = new LocalVariable("x", result == "refined parameter" ? positive : h.Int);
        Expression value = result switch
        {
            "violating literal" or "unrefined return" => h.Literal(-5L, offset: 24),
            "admitted literal" => h.Literal(7L, offset: 24),
            _ => HandBuiltRefinements.Read(parameter, offset: 24),
        };
        var function = h.Built.Interner.GetOrCreateFunctionType([parameter.Type], result == "unrefined return" ? h.Int : positive);
        var lambda = new LambdaExpression(HandBuiltModel.Node(3), [parameter], value, null, false, function);

        var findings = h.Built.Analyze(new RefinementAnalyzer(), new LocalDeclarationStatement(new LocalVariable("g", function), lambda));

        AssertReportedAtTheValue(findings, expected);
    }

    [Theory]
    [InlineData("violating literal", "MIST0271")]
    [InlineData("unproven local", "MIST0272")]
    [InlineData("unmatched text", "MIST0271")]
    [InlineData("admitted literal", null)]
    [InlineData("refined local", null)]
    [InlineData("unrefined element", null)]
    public void AnArrayLiteralElementMeetsItsRefinedElementType(string element, string? expected)
    {
        var h = new HandBuiltRefinements();
        var positive = h.Refine(h.Int, ComparisonKind.GreaterThan, 0L, "Pos");
        var elementType = element switch
        {
            "unmatched text" => h.Regex("^[0-9]+$", "Code"),
            "unrefined element" => h.Int,
            _ => positive,
        };
        Expression value = element switch
        {
            "violating literal" or "unrefined element" => h.Literal(-2L, offset: 24),
            "admitted literal" => h.Literal(2L, offset: 24),
            "unmatched text" => h.Literal("abc", offset: 24),
            "refined local" => HandBuiltRefinements.Local(positive, offset: 24),
            _ => HandBuiltRefinements.Local(h.Int, offset: 24),
        };
        var literal = new ArrayLiteralExpression(HandBuiltModel.Node(3), elementType, [value], h.Sequence(length: 1)) { IsTargetTyped = true };

        var findings = h.Built.Analyze(new RefinementAnalyzer(), HandBuiltRefinements.Evaluate(literal));

        AssertReportedAtTheValue(findings, expected);
    }

    [Theory]
    [InlineData("field", -1L, "MIST0271")]
    [InlineData("property", -2L, "MIST0271")]
    [InlineData("field", null, "MIST0272")]
    [InlineData("property", null, "MIST0272")]
    [InlineData("field", 3L, null)]
    [InlineData("property", 3L, null)]
    [InlineData("unrefined field", -1L, null)]
    [InlineData("unrefined property", -2L, null)]
    public void AMemberInitializerMeetsItsRefinedType(string member, long? initial, string? expected)
    {
        var h = new HandBuiltRefinements();
        var type = member.StartsWith("unrefined", StringComparison.Ordinal) ? h.Int : h.Refine(h.Int, ComparisonKind.GreaterThan, 0L, "Pos");
        Expression value = initial is { } literal ? h.Literal(literal, offset: 24) : HandBuiltRefinements.Local(h.Int, offset: 24);
        object declared = member.EndsWith("field", StringComparison.Ordinal)
            ? new Field("R", type, default, new MemberModifiers()) { Initializer = value }
            : new Property("S", type, new MemberModifiers()) { Getter = new PropertyAccessor { IsAuto = true }, Initializer = value };

        var findings = h.Built.Analyze(new RefinementAnalyzer(), value, member: declared);

        AssertReportedAtTheValue(findings, expected);
    }

    [Theory]
    [InlineData("violating literal", "MIST0271")]
    [InlineData("unproven scrutinee", "MIST0272")]
    [InlineData("admitted literal", null)]
    [InlineData("refined binding", null)]
    [InlineData("scrutinee the guard proved", null)]
    [InlineData("unrefined result", null)]
    public void ASwitchArmValueMeetsItsRefinedResultType(string arm, string? expected)
    {
        var h = new HandBuiltRefinements();
        var positive = h.Refine(h.Int, ComparisonKind.GreaterThan, 0L, "Pos");
        var scrutinee = new LocalVariable("n", h.Int);
        var bound = new LocalVariable("ok", positive);
        Expression value = arm switch
        {
            "violating literal" or "unrefined result" => h.Literal(-1L, offset: 24),
            "admitted literal" => h.Literal(1L, offset: 24),
            "refined binding" => HandBuiltRefinements.Read(bound, offset: 24),
            _ => HandBuiltRefinements.Read(scrutinee, offset: 24),
        };
        Pattern pattern = arm == "refined binding"
            ? new TypeTestPattern(HandBuiltModel.Node(3), positive, bound, null, RefinementPattern.Compose(positive, HandBuiltModel.Node(3), refined => refined.Predicate))
            : new CatchAllPattern(HandBuiltModel.Node(3), h.Int, null);
        var guard = arm == "scrutinee the guard proved" ? h.Binary(HandBuiltRefinements.Read(scrutinee, offset: 3), BinaryOperatorKind.GreaterThan, h.Literal(0L, offset: 3)) : null;
        var otherwise = new SwitchArm(HandBuiltModel.Node(3), new CatchAllPattern(HandBuiltModel.Node(3), h.Int, null), null, h.Literal(2L, offset: 3));
        var switched = new SwitchExpression(HandBuiltModel.Node(3), HandBuiltRefinements.Read(scrutinee, offset: 3),
            [new SwitchArm(HandBuiltModel.Node(3), pattern, guard, value), otherwise], arm == "unrefined result" ? h.Int : positive);

        var findings = h.Built.Analyze(new RefinementAnalyzer(), HandBuiltRefinements.Evaluate(switched));

        AssertReportedAtTheValue(findings, expected);
    }

    [Theory]
    [InlineData("switch arm", "unmatched text", null)]
    [InlineData("switch arm", "violating number", "MIST0271")]
    [InlineData("array element", "unmatched text", null)]
    [InlineData("array element", "violating number", "MIST0271")]
    [InlineData("lambda result", "unmatched text", null)]
    [InlineData("lambda result", "violating number", "MIST0271")]
    [InlineData("switch arm", "unknown number", null)]
    [InlineData("array element", "unknown number", null)]
    [InlineData("lambda result", "unknown number", null)]
    [InlineData("switch arm", "unknown number beside a wider member", "MIST0272")]
    [InlineData("array element", "unknown number beside a wider member", "MIST0272")]
    [InlineData("lambda result", "unknown number beside a wider member", "MIST0272")]
    [InlineData("switch arm", "literal the refined member holds", "MIST0271")]
    [InlineData("array element", "literal the refined member holds", "MIST0271")]
    [InlineData("lambda result", "literal the refined member holds", "MIST0271")]
    public void AValueOfAUnionMembersOwnTypeOwesTheRefinedMemberNoProof(string position, string held, string? expected)
    {
        var h = new HandBuiltRefinements();
        var percent = h.Between(h.Int, 0L, 100L, "Percent");
        var target = h.Built.Interner.GetOrCreateUnionType(held switch
        {
            "unmatched text" => [h.Regex("^[A-Z][1-9]$", "Seat"), h.String],
            "violating number" => [percent, h.String],
            "unknown number" => [percent, h.Int],
            "unknown number beside a wider member" => [percent, h.Built.Type("Int64")],
            _ => [h.Refine(h.Built.Type("Byte"), ComparisonKind.LessThan, 10L, "Digit"), h.Built.Type("Int64")],
        });
        Expression value = held switch
        {
            "unmatched text" => h.Literal("nope", offset: 24),
            "violating number" => h.Literal(-7L, offset: 24),
            "literal the refined member holds" => h.Literal(50L, offset: 24),
            _ => HandBuiltRefinements.Local(h.Int, offset: 24),
        };
        var function = h.Built.Interner.GetOrCreateFunctionType([], target);
        Statement site = position switch
        {
            "array element" => HandBuiltRefinements.Evaluate(new ArrayLiteralExpression(HandBuiltModel.Node(3), target, [value], h.Sequence(length: 1)) { IsTargetTyped = true }),
            "lambda result" => new LocalDeclarationStatement(new LocalVariable("g", function), new LambdaExpression(HandBuiltModel.Node(3), [], value, null, false, function)),
            _ => HandBuiltRefinements.Evaluate(new SwitchExpression(
                HandBuiltModel.Node(3), HandBuiltRefinements.Local(h.Int, "k", offset: 3),
                [new SwitchArm(HandBuiltModel.Node(3), new CatchAllPattern(HandBuiltModel.Node(3), h.Int, null), null, value)], target)),
        };

        var findings = h.Built.Analyze(new RefinementAnalyzer(), site);

        AssertReportedAtTheValue(findings, expected);
    }

    [Theory]
    [InlineData("refinement type pattern", null)]
    [InlineData("refinement type pattern with a binding", null)]
    [InlineData("comparison pattern", null)]
    [InlineData("another variable", "MIST0272")]
    [InlineData("scrutinee its own guard wrote", "MIST0272")]
    [InlineData("scrutinee an earlier guard wrote", "MIST0272")]
    public void AMatchedArmNarrowsTheScrutineeItTested(string arm, string? expected)
    {
        var h = new HandBuiltRefinements();
        var positive = h.Refine(h.Int, ComparisonKind.GreaterThan, 0L, "Pos");
        var scrutinee = new LocalVariable("n", h.Int);
        var written = h.Binary(
            HandBuiltRefinements.Assign(HandBuiltRefinements.Read(scrutinee, offset: 3), HandBuiltRefinements.Local(h.Int, "m", offset: 3)),
            arm == "scrutinee its own guard wrote" ? BinaryOperatorKind.LessThan : BinaryOperatorKind.GreaterThan, h.Literal(100L, offset: 3));
        Pattern pattern = arm == "comparison pattern"
            ? h.Compare(h.Int, ComparisonKind.GreaterThan, 0L)
            : new TypeTestPattern(
                HandBuiltModel.Node(3), positive, arm == "refinement type pattern with a binding" ? new LocalVariable("k", positive) : null, null,
                RefinementPattern.Compose(positive, HandBuiltModel.Node(3), refined => refined.Predicate));
        var value = HandBuiltRefinements.Read(arm == "another variable" ? new LocalVariable("m", h.Int) : scrutinee, offset: 24);
        var matched = new SwitchArm(HandBuiltModel.Node(3), pattern, arm == "scrutinee its own guard wrote" ? written : null, value);
        var earlier = new SwitchArm(HandBuiltModel.Node(3), new CatchAllPattern(HandBuiltModel.Node(3), h.Int, null), written, h.Literal(2L, offset: 3));
        var otherwise = new SwitchArm(HandBuiltModel.Node(3), new CatchAllPattern(HandBuiltModel.Node(3), h.Int, null), null, h.Literal(2L, offset: 3));
        var switched = new SwitchExpression(HandBuiltModel.Node(3), HandBuiltRefinements.Read(scrutinee, offset: 3),
            arm == "scrutinee an earlier guard wrote" ? [earlier, matched, otherwise] : [matched, otherwise], positive);

        var findings = h.Built.Analyze(new RefinementAnalyzer(), HandBuiltRefinements.Evaluate(switched));

        AssertReportedAtTheValue(findings, expected);
    }

    [Theory]
    [InlineData("both bounds rejected", null)]
    [InlineData("lower bound rejected, upper bound matched", null)]
    [InlineData("guard rejected through its binding", null)]
    [InlineData("only the lower bound rejected", "MIST0272")]
    [InlineData("rejected by a pattern or by its guard", "MIST0272")]
    [InlineData("rejected after an earlier guard wrote the scrutinee", "MIST0272")]
    [InlineData("guard rejected after an earlier guard wrote the scrutinee", "MIST0272")]
    public void AnArmKnowsWhatTheArmsBeforeItRejected(string arms, string? expected)
    {
        var h = new HandBuiltRefinements();
        var percent = h.Between(h.Int, 0L, 100L, "Percent");
        var scrutinee = new LocalVariable("n", h.Int);
        var low = new LocalVariable("low", h.Int);
        var rest = new LocalVariable("rest", h.Int);
        var value = HandBuiltRefinements.Read(arms == "guard rejected through its binding" ? rest : scrutinee, offset: 24);
        var negative = h.Compare(h.Int, ComparisonKind.LessThan, 0L);
        var writes = arm(anything(), h.Literal(1L, offset: 3), h.Binary(
            HandBuiltRefinements.Assign(HandBuiltRefinements.Read(scrutinee, offset: 3), HandBuiltRefinements.Local(h.Int, "m", offset: 3)),
            BinaryOperatorKind.GreaterThan, h.Literal(100L, offset: 3)));
        var belowZero = arm(anything(low), h.Literal(1L, offset: 3), h.Binary(HandBuiltRefinements.Read(low, offset: 3), BinaryOperatorKind.LessThan, h.Literal(0L, offset: 3)));
        var above = arm(h.Compare(h.Int, ComparisonKind.GreaterThan, 100L), h.Literal(1L, offset: 3));
        IReadOnlyList<SwitchArm> written = arms switch
        {
            "both bounds rejected" => [arm(negative, h.Literal(1L, offset: 3)), above, arm(anything(), value)],
            "lower bound rejected, upper bound matched" =>
                [arm(negative, h.Literal(1L, offset: 3)), arm(h.Compare(h.Int, ComparisonKind.LessThanOrEqual, 100L), value), arm(anything(), h.Literal(1L, offset: 3))],
            "guard rejected through its binding" => [belowZero, above, arm(anything(rest), value)],
            "only the lower bound rejected" => [arm(negative, h.Literal(1L, offset: 3)), arm(anything(), value)],
            "rejected by a pattern or by its guard" =>
                [arm(negative, h.Literal(1L, offset: 3), HandBuiltRefinements.Local(h.Bool, "flag", offset: 3)), above, arm(anything(), value)],
            "rejected after an earlier guard wrote the scrutinee" => [writes, arm(negative, h.Literal(1L, offset: 3)), above, arm(anything(), value)],
            _ => [writes, belowZero, above, arm(anything(), value)],
        };

        var findings = h.Built.Analyze(
            new RefinementAnalyzer(), HandBuiltRefinements.Evaluate(new SwitchExpression(HandBuiltModel.Node(3), HandBuiltRefinements.Read(scrutinee, offset: 3), written, percent)));

        AssertReportedAtTheValue(findings, expected);

        CatchAllPattern anything(LocalVariable? binding = null)
        {
            return new CatchAllPattern(HandBuiltModel.Node(3), h.Int, binding);
        }

        static SwitchArm arm(Pattern pattern, Expression result, Expression? guard = null)
        {
            return new SwitchArm(HandBuiltModel.Node(3), pattern, guard, result);
        }
    }

    [Theory]
    [InlineData("element matched", null)]
    [InlineData("element rejected", null)]
    [InlineData("element matched and bound", null)]
    [InlineData("element of a tuple local matched", null)]
    [InlineData("element of a tuple local rejected, then bound", null)]
    [InlineData("list element matched and bound", null)]
    [InlineData("another element matched", "MIST0272")]
    [InlineData("rejected through either element", "MIST0272")]
    [InlineData("element matched after a guard wrote it", "MIST0272")]
    [InlineData("element of a tuple local matched after a guard", null)]
    [InlineData("rejected through either element, then one matched", null)]
    [InlineData("rejected through either element under both answers of the other", null)]
    [InlineData("an element tested for its own type and another rejected", null)]
    [InlineData("element of a tuple local matched after a guard wrote it", "MIST0272")]
    [InlineData("element of a tuple local matched after the scrutinee wrote it", "MIST0272")]
    public void AnArmKnowsWhatAPatternTestedOfAPart(string arms, string? expected)
    {
        var h = new HandBuiltRefinements();
        var natural = h.Refine(h.Int, ComparisonKind.GreaterThanOrEqual, 0L, "Natural");
        var pairType = h.Built.Interner.GetOrCreateTupleType([h.Int, h.Int]);
        var n = new LocalVariable("n", h.Int);
        var m = new LocalVariable("m", h.Int);
        var x = new LocalVariable("x", h.Int);
        var pair = new LocalVariable("pair", pairType);
        var first = FactReading.Through(HandBuiltRefinements.Read(pair, offset: 24), pairType.PositionalFields[0]);
        var one = h.Literal(1L, offset: 3);
        var atLeastZero = h.Compare(h.Int, ComparisonKind.GreaterThanOrEqual, 0L);
        var negative = h.Compare(h.Int, ComparisonKind.LessThan, 0L);
        var bound = new ConjunctionPattern(HandBuiltModel.Node(3), h.Int, [atLeastZero, anything(x)]);
        var writes = arm(tuple(anything(), anything()), one, h.Binary(
            HandBuiltRefinements.Assign(HandBuiltRefinements.Read(n, offset: 3), HandBuiltRefinements.Read(m, offset: 3)), BinaryOperatorKind.GreaterThan, h.Literal(100L, offset: 3)));
        var flagged = arm(tuple(anything(), anything()), one, HandBuiltRefinements.Local(h.Bool, "flag", offset: 3));
        var store = HandBuiltRefinements.Assign(FactReading.Through(HandBuiltRefinements.Read(pair, offset: 3), pairType.PositionalFields[0]), HandBuiltRefinements.Read(m, offset: 3));
        var stores = arm(tuple(anything(), anything()), one, h.Binary(store, BinaryOperatorKind.GreaterThan, h.Literal(100L, offset: 3)));
        var outerType = h.Built.Interner.GetOrCreateTupleType([pairType, h.Int]);
        var outer = new TupleLiteralExpression(HandBuiltModel.Node(3), [HandBuiltRefinements.Read(pair, offset: 3), store], [null, null], outerType);
        var inner = new TuplePattern(HandBuiltModel.Node(3), [tuple(atLeastZero, anything()), anything()], outerType, null, null);
        var listed = new ListPattern(HandBuiltModel.Node(3), [new ListPatternElement(bound, false, h.Int), new ListPatternElement(null, true, null)], h.Sequence());
        Expression literal = new TupleLiteralExpression(HandBuiltModel.Node(3), [HandBuiltRefinements.Read(n, offset: 3), HandBuiltRefinements.Read(m, offset: 3)], [null, null], pairType);
        (Expression Scrutinee, IReadOnlyList<SwitchArm> Arms) written = arms switch
        {
            "element matched" => (literal, [arm(tuple(atLeastZero, anything()), read(n)), arm(anything(), one)]),
            "element rejected" => (literal, [arm(tuple(negative, anything()), one), arm(anything(), read(n))]),
            "element matched and bound" => (literal, [arm(tuple(bound, anything()), read(x)), arm(anything(), one)]),
            "element of a tuple local matched" => (HandBuiltRefinements.Read(pair, offset: 3), [arm(tuple(atLeastZero, anything()), first), arm(anything(), one)]),
            "element of a tuple local rejected, then bound" => (HandBuiltRefinements.Read(pair, offset: 3), [arm(tuple(negative, anything()), one), arm(tuple(anything(x), anything()), read(x))]),
            "list element matched and bound" => (HandBuiltRefinements.Local(h.Sequence(), "items", offset: 3), [arm(listed, read(x)), arm(anything(), one)]),
            "another element matched" => (literal, [arm(tuple(atLeastZero, anything()), read(m)), arm(anything(), one)]),
            "rejected through either element" => (literal, [arm(tuple(negative, h.Compare(h.Int, ComparisonKind.Equal, 1L)), one), arm(anything(), read(n))]),
            "element matched after a guard wrote it" => (literal, [writes, arm(tuple(atLeastZero, anything()), read(n)), arm(anything(), one)]),
            "rejected through either element, then one matched" => (literal, [arm(tuple(negative, negative), one), arm(tuple(anything(), negative), read(n)), arm(anything(), one)]),
            "rejected through either element under both answers of the other" => (literal, [arm(tuple(negative, negative), one), arm(tuple(negative, atLeastZero), one), arm(anything(), read(n))]),
            "an element tested for its own type and another rejected" => (literal,
                [arm(tuple(new TypeTestPattern(HandBuiltModel.Node(3), h.Int, null), negative), one), arm(anything(), read(m))]),
            "element of a tuple local matched after a guard wrote it" => (HandBuiltRefinements.Read(pair, offset: 3), [stores, arm(tuple(atLeastZero, anything()), first), arm(anything(), one)]),
            "element of a tuple local matched after the scrutinee wrote it" => (outer, [arm(inner, first), arm(anything(), one)]),
            _ => (HandBuiltRefinements.Read(pair, offset: 3), [flagged, arm(tuple(atLeastZero, anything()), first), arm(anything(), one)]),
        };

        var findings = h.Built.Analyze(new RefinementAnalyzer(), HandBuiltRefinements.Evaluate(new SwitchExpression(HandBuiltModel.Node(3), written.Scrutinee, written.Arms, natural)));

        AssertReportedAtTheValue(findings, expected);

        CatchAllPattern anything(LocalVariable? binding = null)
        {
            return new CatchAllPattern(HandBuiltModel.Node(3), h.Int, binding);
        }

        TuplePattern tuple(Pattern left, Pattern right)
        {
            return new TuplePattern(HandBuiltModel.Node(3), [left, right], pairType, null, null);
        }

        static Expression read(LocalVariable local)
        {
            return HandBuiltRefinements.Read(local, offset: 24);
        }

        static SwitchArm arm(Pattern pattern, Expression result, Expression? guard = null)
        {
            return new SwitchArm(HandBuiltModel.Node(3), pattern, guard, result);
        }
    }

    [Theory]
    [InlineData("type and comparison matched and bound", null)]
    [InlineData("type matched, its guard rejected, type matched again", null)]
    [InlineData("another type rejected, type matched", "MIST0272")]
    [InlineData("comparison held", null)]
    [InlineData("comparison rejected", null)]
    [InlineData("comparison of another value held", "MIST0272")]
    [InlineData("unsigned bound rejected", null)]
    [InlineData("unsigned bound at the end of long rejected", "MIST0272")]
    [InlineData("unsigned bound past the end of long matched", "MIST0272")]
    [InlineData("type and comparison rejected, type matched", null)]
    [InlineData("another type and comparison rejected, type matched", "MIST0272")]
    [InlineData("both comparisons held", null)]
    [InlineData("either comparison held", "MIST0272")]
    [InlineData("denied comparison held", null)]
    [InlineData("pattern test held", null)]
    [InlineData("comparison held after a guarded arm", null)]
    [InlineData("rejected after a guard wrote the scrutinee, then bound", null)]
    [InlineData("bound after a guard wrote the scrutinee, the scrutinee read", "MIST0272")]
    public void AnArmKnowsWhatATestOfTheWholeValueSettles(string arms, string? expected)
    {
        var h = new HandBuiltRefinements();
        var natural = h.Refine(h.Int, ComparisonKind.GreaterThanOrEqual, 0L, "Natural");
        var wide = h.Built.Type("UInt64");
        var small = h.Refine(wide, ComparisonKind.LessThanOrEqual, 100L, "Small");
        var o = HandBuiltRefinements.Local(h.Built.Type("Object"), "o", offset: 3);
        var n = new LocalVariable("n", h.Int);
        var m = new LocalVariable("m", h.Int);
        var v = new LocalVariable("v", h.Int);
        var w = new LocalVariable("w", h.Int);
        var big = new LocalVariable("big", wide);
        var one = h.Literal(1L, offset: 3);
        var atLeastZero = h.Compare(h.Int, ComparisonKind.GreaterThanOrEqual, 0L);
        var typed = new ConjunctionPattern(HandBuiltModel.Node(3), h.Int, [new TypeTestPattern(HandBuiltModel.Node(3), h.Int, null), atLeastZero, new CatchAllPattern(HandBuiltModel.Node(3), h.Int, w)]);
        var guarded = arm(new TypeTestPattern(HandBuiltModel.Node(3), h.Int, v), one, h.Binary(HandBuiltRefinements.Read(v, offset: 3), BinaryOperatorKind.LessThan, h.Literal(0L, offset: 3)));
        var again = arm(new TypeTestPattern(HandBuiltModel.Node(3), h.Int, w), read(w));
        var otherwise = arm(new CatchAllPattern(HandBuiltModel.Node(3), h.Int, null), one);
        var isTrue = h.Compare(h.Bool, ComparisonKind.Equal, true);
        var last = long.MaxValue;
        var negative = h.Compare(h.Int, ComparisonKind.LessThan, 0L);
        var isFalse = arm(h.Compare(h.Bool, ComparisonKind.Equal, false), one, HandBuiltRefinements.Local(h.Bool, "flag", offset: 3));
        var rewrites = arm(negative, one, h.Binary(
            HandBuiltRefinements.Assign(HandBuiltRefinements.Read(n, offset: 3), HandBuiltRefinements.Read(m, offset: 3)), BinaryOperatorKind.GreaterThan, h.Literal(100L, offset: 3)));
        (Expression Scrutinee, IMistType Target, IReadOnlyList<SwitchArm> Arms) written = arms switch
        {
            "type and comparison rejected, type matched" => (o, natural, [arm(new ConjunctionPattern(HandBuiltModel.Node(3), h.Int, [new TypeTestPattern(HandBuiltModel.Node(3), h.Int, null), negative]), one), again, otherwise]),
            "another type and comparison rejected, type matched" => (o, natural,
                [arm(new ConjunctionPattern(HandBuiltModel.Node(3), h.Built.Type("Int64"), [new TypeTestPattern(HandBuiltModel.Node(3), h.Built.Type("Int64"), null), h.Compare(h.Built.Type("Int64"), ComparisonKind.LessThan, 0L)]), one), again, otherwise]),
            "both comparisons held" => (h.And(compare(n, BinaryOperatorKind.GreaterThanOrEqual), compare(m, BinaryOperatorKind.GreaterThanOrEqual)), natural, [arm(isTrue, read(n)), otherwise]),
            "either comparison held" => (h.Binary(compare(n, BinaryOperatorKind.GreaterThanOrEqual), BinaryOperatorKind.LogicalOr, compare(m, BinaryOperatorKind.GreaterThanOrEqual)), natural, [arm(isTrue, read(n)), otherwise]),
            "denied comparison held" => (h.Not(compare(n, BinaryOperatorKind.LessThan)), natural, [arm(isTrue, read(n)), otherwise]),
            "pattern test held" => (new IsPatternExpression(HandBuiltModel.Node(3), HandBuiltRefinements.Read(n, offset: 3), atLeastZero, h.Bool), natural, [arm(isTrue, read(n)), otherwise]),
            "comparison held after a guarded arm" => (compare(n, BinaryOperatorKind.GreaterThanOrEqual), natural, [isFalse, arm(isTrue, read(n)), otherwise]),
            "rejected after a guard wrote the scrutinee, then bound" => (HandBuiltRefinements.Read(n, offset: 3), natural, [rewrites, arm(negative, one), arm(new CatchAllPattern(HandBuiltModel.Node(3), h.Int, w), read(w))]),
            "bound after a guard wrote the scrutinee, the scrutinee read" => (HandBuiltRefinements.Read(n, offset: 3), natural, [rewrites, arm(new CatchAllPattern(HandBuiltModel.Node(3), h.Int, w), read(n))]),
            "type and comparison matched and bound" => (o, natural, [arm(typed, read(w)), otherwise]),
            "type matched, its guard rejected, type matched again" => (o, natural, [guarded, again, otherwise]),
            "another type rejected, type matched" => (o, natural, [arm(new TypeTestPattern(HandBuiltModel.Node(3), h.String, null), one), again, otherwise]),
            "comparison held" => (compare(n, BinaryOperatorKind.GreaterThanOrEqual), natural, [arm(isTrue, read(n)), otherwise]),
            "comparison rejected" => (compare(n, BinaryOperatorKind.LessThan), natural, [arm(isTrue, one), arm(new CatchAllPattern(HandBuiltModel.Node(3), h.Bool, null), read(n))]),
            "comparison of another value held" => (compare(m, BinaryOperatorKind.GreaterThanOrEqual), natural, [arm(isTrue, read(n)), otherwise]),
            "unsigned bound rejected" => (HandBuiltRefinements.Read(big, offset: 3), small, [arm(h.Compare(wide, ComparisonKind.GreaterThan, 100L), one), arm(new CatchAllPattern(HandBuiltModel.Node(3), wide, null), read(big))]),
            "unsigned bound at the end of long rejected" => (HandBuiltRefinements.Read(big, offset: 3), small,
                [arm(h.Compare(wide, ComparisonKind.LessThanOrEqual, last), one), arm(new CatchAllPattern(HandBuiltModel.Node(3), wide, null), read(big))]),
            _ => (HandBuiltRefinements.Read(big, offset: 3), small, [arm(h.Compare(wide, ComparisonKind.GreaterThan, last), read(big)), arm(new CatchAllPattern(HandBuiltModel.Node(3), wide, null), one)]),
        };

        var findings = h.Built.Analyze(new RefinementAnalyzer(), HandBuiltRefinements.Evaluate(new SwitchExpression(HandBuiltModel.Node(3), written.Scrutinee, written.Arms, written.Target)));

        AssertReportedAtTheValue(findings, expected);

        Expression compare(LocalVariable local, BinaryOperatorKind kind)
        {
            return h.Binary(HandBuiltRefinements.Read(local, offset: 3), kind, h.Literal(0L, offset: 3));
        }

        static Expression read(LocalVariable local)
        {
            return HandBuiltRefinements.Read(local, offset: 24);
        }

        static SwitchArm arm(Pattern pattern, Expression result, Expression? guard = null)
        {
            return new SwitchArm(HandBuiltModel.Node(3), pattern, guard, result);
        }
    }

    [Theory]
    [InlineData("typed member matched, whole bound", null)]
    [InlineData("typed member rejected, type matched", null)]
    [InlineData("member bound, its guard rejected, member bound again", null)]
    [InlineData("member rejected under the value's own type, whole bound", null)]
    [InlineData("typed member rejected, another member read", "MIST0272")]
    public void AnArmKnowsWhatAPatternTestedOfAStableMember(string arms, string? expected)
    {
        var h = new HandBuiltRefinements();
        var natural = h.Refine(h.Int, ComparisonKind.GreaterThanOrEqual, 0L, "Natural");
        var point = HandBuiltModel.Class("Pt");
        var x = member("X");
        var y = member("Y");
        var o = HandBuiltRefinements.Local(h.Built.Type("Object"), "o", offset: 3);
        var p = new LocalVariable("p", point);
        var w = new LocalVariable("w", point);
        var low = new LocalVariable("low", h.Int);
        var rest = new LocalVariable("rest", h.Int);
        var one = h.Literal(1L, offset: 3);
        var typed = new TypeTestPattern(HandBuiltModel.Node(3), point, null);
        var otherwise = arm(new CatchAllPattern(HandBuiltModel.Node(3), point, null), one);
        (Expression Scrutinee, IReadOnlyList<SwitchArm> Arms) written = arms switch
        {
            "typed member matched, whole bound" => (o, [arm(property(h.Compare(h.Int, ComparisonKind.GreaterThanOrEqual, 0L), typed, p), through(p, x)), otherwise]),
            "typed member rejected, type matched" => (o, [arm(property(h.Compare(h.Int, ComparisonKind.LessThan, 0L), typed), one), arm(new TypeTestPattern(HandBuiltModel.Node(3), point, w), through(w, x)), otherwise]),
            "member bound, its guard rejected, member bound again" => (HandBuiltRefinements.Read(p, offset: 3),
                [
                    arm(property(new CatchAllPattern(HandBuiltModel.Node(3), h.Int, low)), one, h.Binary(HandBuiltRefinements.Read(low, offset: 3), BinaryOperatorKind.LessThan, h.Literal(0L, offset: 3))),
                    arm(property(new CatchAllPattern(HandBuiltModel.Node(3), h.Int, rest)), HandBuiltRefinements.Read(rest, offset: 24)),
                ]),
            "member rejected under the value's own type, whole bound" => (HandBuiltRefinements.Read(p, offset: 3),
                [arm(property(h.Compare(h.Int, ComparisonKind.LessThan, 0L), typed), one), arm(new CatchAllPattern(HandBuiltModel.Node(3), point, w), through(w, x))]),
            _ => (o, [arm(property(h.Compare(h.Int, ComparisonKind.LessThan, 0L), typed), one), arm(new TypeTestPattern(HandBuiltModel.Node(3), point, w), through(w, y)), otherwise]),
        };

        var findings = h.Built.Analyze(new RefinementAnalyzer(), HandBuiltRefinements.Evaluate(new SwitchExpression(HandBuiltModel.Node(3), written.Scrutinee, written.Arms, natural)));

        AssertReportedAtTheValue(findings, expected);

        Field member(string name)
        {
            var field = new Field(name, h.Int, OwnershipKind.Unrestricted, new MemberModifiers { Accessibility = Accessibility.Public, IsReadonly = true }) { DeclaringType = point };
            point.FieldsList.Add(field);
            return field;
        }

        PropertyPattern property(Pattern tested, TypeTestPattern? type = null, LocalVariable? binding = null)
        {
            return new PropertyPattern(HandBuiltModel.Node(3), point, [new PropertySubpattern(HandBuiltModel.Node(3), "X", tested, h.Int, new FieldResult(x, point, []))], binding, type);
        }

        static Expression through(LocalVariable local, Field field)
        {
            return FactReading.Through(HandBuiltRefinements.Read(local, offset: 24), field);
        }

        static SwitchArm arm(Pattern pattern, Expression result, Expression? guard = null)
        {
            return new SwitchArm(HandBuiltModel.Node(3), pattern, guard, result);
        }
    }

    [Theory]
    [InlineData(1L, null)]
    [InlineData(2L, "MIST0272")]
    public void AnArmNoValueReachesOwesNoProof(long nested, string? expected)
    {
        var h = new HandBuiltRefinements();
        var positive = h.Refine(h.Int, ComparisonKind.GreaterThan, 0L, "Pos");
        var scrutinee = new LocalVariable("n", h.Int);
        var inner = switched(nested, h.Literal(1L, offset: 3), HandBuiltRefinements.Local(h.Int, "m", offset: 24));

        var findings = h.Built.Analyze(new RefinementAnalyzer(), HandBuiltRefinements.Evaluate(switched(1L, inner, h.Literal(1L, offset: 3))));

        AssertReportedAtTheValue(findings, expected);

        SwitchExpression switched(long constant, Expression matched, Expression otherwise)
        {
            return new SwitchExpression(HandBuiltModel.Node(3), HandBuiltRefinements.Read(scrutinee, offset: 3),
                [
                    new SwitchArm(HandBuiltModel.Node(3), h.Compare(h.Int, ComparisonKind.Equal, constant), null, matched),
                    new SwitchArm(HandBuiltModel.Node(3), new CatchAllPattern(HandBuiltModel.Node(3), h.Int, null), null, otherwise),
                ],
                positive);
        }
    }

    [Theory]
    [InlineData("array element", "admitted assignment", null)]
    [InlineData("array element", "violating assignment", "MIST0271")]
    [InlineData("array element", "value before its decrement", null)]
    [InlineData("array element", "value after its decrement", "MIST0271")]
    [InlineData("lambda result", "admitted assignment", null)]
    [InlineData("lambda result", "violating assignment", "MIST0271")]
    [InlineData("switch arm", "admitted assignment", null)]
    [InlineData("switch arm", "violating assignment", "MIST0271")]
    [InlineData("switch arm", "value before its decrement", null)]
    [InlineData("switch arm", "value after its decrement", "MIST0271")]
    public void AValueThatWritesIsJudgedByWhatItYields(string position, string value, string? expected)
    {
        var h = new HandBuiltRefinements();
        var positive = h.Refine(h.Int, ComparisonKind.GreaterThan, 0L, "Pos");
        var counter = new LocalVariable("n", h.Int);
        var target = HandBuiltRefinements.Read(counter, offset: 24);
        Expression written = value switch
        {
            "admitted assignment" => new AssignmentExpression(HandBuiltModel.Node(24), target, h.Literal(5L, offset: 3), h.Int),
            "violating assignment" => new AssignmentExpression(HandBuiltModel.Node(24), target, h.Literal(-5L, offset: 3), h.Int),
            _ => new CompoundAssignmentExpression(
                HandBuiltModel.Node(24), target, BinaryOperatorKind.Subtract, h.Literal(1L, offset: 3), h.Int, null,
                value == "value before its decrement" ? IncrementForm.Postfix : IncrementForm.Prefix),
        };
        var function = h.Built.Interner.GetOrCreateFunctionType([], positive);
        Statement site = position switch
        {
            "array element" => HandBuiltRefinements.Evaluate(
                new ArrayLiteralExpression(HandBuiltModel.Node(3), positive, [written], h.Sequence(length: 1)) { IsTargetTyped = true }),
            "lambda result" => new LocalDeclarationStatement(
                new LocalVariable("g", function), new LambdaExpression(HandBuiltModel.Node(3), [], written, null, false, function)),
            _ => HandBuiltRefinements.Evaluate(new SwitchExpression(
                HandBuiltModel.Node(3), HandBuiltRefinements.Local(h.Int, "k", offset: 3),
                [new SwitchArm(HandBuiltModel.Node(3), new CatchAllPattern(HandBuiltModel.Node(3), h.Int, null), null, written)], positive)),
        };

        var findings = h.Built.Analyze(
            new RefinementAnalyzer(), HandBuiltModel.Block(new LocalDeclarationStatement(counter, h.Literal(1L, offset: 3)), site));

        AssertReportedAtTheValue(findings, expected);
    }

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
    public void ATypedForeachVariableMeetsItsRefinedType(string element, string variable, bool converts, string? expected)
    {
        var h = new HandBuiltRefinements();
        var types = ElementTypes(h);
        var array = h.Built.Interner.GetOrCreateConstructedType(((ConstructedType)h.Sequence()).Definition, [types[element], new LiftedType(h.Int, 2L)]);
        var collection = HandBuiltRefinements.Local(array, "items", offset: 24);
        var loop = new ForEachStatement(
            new LocalVariable("item", types[variable]), collection, HandBuiltModel.Block(), converts ? Widened(collection, types[element], types["Int64"]) : null);

        var findings = h.Built.Analyze(new RefinementAnalyzer(), loop);

        AssertReportedAtTheValue(findings, expected);
    }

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