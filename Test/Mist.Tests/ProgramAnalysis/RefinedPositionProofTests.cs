using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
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
    public void AValueOfAUnionMembersOwnTypeOwesTheRefinedMemberNoProof(string position, string held, string? expected)
    {
        var h = new HandBuiltRefinements();
        var seat = h.Regex("^[A-Z][1-9]$", "Seat");
        var target = h.Built.Interner.GetOrCreateUnionType(held == "unmatched text" ? [seat, h.String] : [h.Between(h.Int, 0L, 100L, "Percent"), h.String]);
        Expression value = held == "unmatched text" ? h.Literal("nope", offset: 24) : h.Literal(-7L, offset: 24);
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

    [Theory]
    [InlineData("Int32", "Pos", false, "MIST0272")]
    [InlineData("Pos", "Adult", false, "MIST0273")]
    [InlineData("Int32", "BigPos", true, "MIST0272")]
    [InlineData("Adult", "Pos", false, null)]
    [InlineData("Pos", "Pos", false, null)]
    [InlineData("Pos", "BigPos", true, null)]
    [InlineData("Pos", "Int32", false, null)]
    [InlineData("Int32", "Int64", true, null)]
    public void ATypedForeachVariableMeetsItsRefinedType(string element, string variable, bool converts, string? expected)
    {
        var h = new HandBuiltRefinements();
        var wide = h.Built.Type("Int64");
        var types = new Dictionary<string, IMistType>
        {
            ["Int32"] = h.Int,
            ["Int64"] = wide,
            ["Pos"] = h.Refine(h.Int, ComparisonKind.GreaterThan, 0L, "Pos"),
            ["Adult"] = h.Refine(h.Int, ComparisonKind.GreaterThanOrEqual, 18L, "Adult"),
            ["BigPos"] = h.Refine(wide, ComparisonKind.GreaterThan, h.Literal(0L, wide), "BigPos"),
        };
        var array = h.Built.Interner.GetOrCreateConstructedType(((ConstructedType)h.Sequence()).Definition, [types[element], new LiftedType(h.Int, 2L)]);
        var collection = HandBuiltRefinements.Local(array, "items", offset: 24);
        var conversion = converts
            ? new ImplicitConversionExpression(collection.Node, new ElementReadExpression(collection.Node, types[element]), wide, [])
            : null;
        var loop = new ForEachStatement(new LocalVariable("item", types[variable]), collection, HandBuiltModel.Block(), conversion);

        var findings = h.Built.Analyze(new RefinementAnalyzer(), loop);

        AssertReportedAtTheValue(findings, expected);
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