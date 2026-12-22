using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class RejectedArmProofTests
{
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

        RefinedPositionProofTests.AssertReportedAtTheValue(findings, expected);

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

        RefinedPositionProofTests.AssertReportedAtTheValue(findings, expected);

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

        RefinedPositionProofTests.AssertReportedAtTheValue(findings, expected);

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

        RefinedPositionProofTests.AssertReportedAtTheValue(findings, expected);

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

        RefinedPositionProofTests.AssertReportedAtTheValue(findings, expected);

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
}