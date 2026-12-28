using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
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
    [InlineData(false, false, "MIST0271")]
    [InlineData(true, false, null)]
    [InlineData(true, true, null)]
    public void ARefinedDeclarationTriggersReachabilityForADeadLambda(bool declare, bool initialize, string? expected)
    {
        var h = new HandBuiltRefinements();
        var positive = h.Refine(h.Int, ComparisonKind.GreaterThan, 0L, "Pos");
        var function = h.Built.Interner.GetOrCreateFunctionType([], positive);
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], h.Literal(0L, offset: 24), null, false, function);
        var binding = new LocalDeclarationStatement(new LocalVariable("f", function), lambda);
        var branch = declare
            ? HandBuiltRefinements.If(h.Literal(false), new LocalDeclarationStatement(new LocalVariable("x", positive), initialize ? h.Literal(1L) : null), binding)
            : HandBuiltRefinements.If(h.Literal(false), binding);

        AssertReportedAtTheValue(h.Built.Analyze(new RefinementAnalyzer(), branch), expected);
    }

    [Fact]
    public void ADeadBranchWithAProofRequestDoesNotLaunchItsLambda()
    {
        var h = new HandBuiltRefinements();
        var positive = h.Refine(h.Int, ComparisonKind.GreaterThan, 0L, "Pos");
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], h.Literal(-1L), null, false,
            h.Built.Interner.GetOrCreateFunctionType([], positive));
        var branch = HandBuiltRefinements.If(h.Literal(false), HandBuiltRefinements.Need(h.Literal(0L), positive), HandBuiltRefinements.Evaluate(lambda));

        Assert.Empty(h.Built.Analyze(new RefinementAnalyzer(), branch));
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, "MIST0271")]
    public void OnlyTheReachedArmOfANestedSwitchOwesItsResult(bool guard, string? expected)
    {
        var h = new HandBuiltRefinements();
        var positive = h.Refine(h.Int, ComparisonKind.GreaterThan, 0L, "Pos");
        var guarded = new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), h.Int, null),
            h.Literal(guard), h.Literal(-1L, offset: 24));
        var fallback = new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), h.Int, null),
            null, h.Literal(1L));
        var choice = new SwitchExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(h.Int), [guarded, fallback], positive);
        var inner = new LambdaExpression(HandBuiltModel.Node(), [], choice, null, false, h.Built.Interner.GetOrCreateFunctionType([], h.Int));
        var outer = new LambdaExpression(HandBuiltModel.Node(), [], inner, null, false, h.Built.Interner.GetOrCreateFunctionType([], inner.Type));

        var findings = h.Built.Analyze(new RefinementAnalyzer(), HandBuiltRefinements.Evaluate(outer));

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
    [InlineData("switch arm", "unknown number beside a wider member", null)]
    [InlineData("array element", "unknown number beside a wider member", null)]
    [InlineData("lambda result", "unknown number beside a wider member", null)]
    [InlineData("switch arm", "literal the refined member holds", null)]
    [InlineData("array element", "literal the refined member holds", null)]
    [InlineData("lambda result", "literal the refined member holds", null)]
    [InlineData("switch arm", "unknown number beside a narrower member", "MIST0272")]
    [InlineData("array element", "unknown number beside a narrower member", "MIST0272")]
    [InlineData("lambda result", "unknown number beside a narrower member", "MIST0272")]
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
            "unknown number beside a narrower member" => [percent, h.Built.Type("Byte")],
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
    [InlineData("switch arm", "violating literal", "Pos", "Int32", null)]
    [InlineData("switch arm", "unproven local", "Pos", "Int64", null)]
    [InlineData("switch arm", "violating literal", "Pos", "Byte", "MIST0271")]
    [InlineData("coalesce fallback", "violating literal", "Pos", "Int32", null)]
    [InlineData("coalesce fallback", "unproven local", "Pos", "Int32", null)]
    [InlineData("coalesce fallback", "violating literal", "Pos", "Int64", null)]
    [InlineData("coalesce fallback", "violating literal", "Pos", "Byte", "MIST0271")]
    [InlineData("indexer getter", "violating literal", "Pos", "Int32", null)]
    [InlineData("indexer getter", "unproven local", "Pos", "Int32", null)]
    [InlineData("indexer getter", "unproven local", "Pos", "Int64", null)]
    [InlineData("indexer getter", "unproven local", "Pos", "Byte", "MIST0272")]
    [InlineData("deconstructed literal", "violating literal", "Pos", "Int32", null)]
    [InlineData("deconstructed literal", "unproven local", "Pos", "Int32", null)]
    [InlineData("deconstructed literal", "violating literal", "Pos", "Int64", null)]
    [InlineData("deconstructed literal", "violating literal", "Pos", "Byte", "MIST0271")]
    [InlineData("default entry", "violating literal", "Pos", "Int32", null)]
    [InlineData("deconstructed variable", "unproven local", "Pos", "Int32", null)]
    [InlineData("coalesce fallback", "violating literal", "Ratio", "Int64", null)]
    [InlineData("coalesce fallback", "fitting literal", "Digit", "Int64", null)]
    [InlineData("indexer getter", "unproven local", "Ratio", "Int64", null)]
    [InlineData("indexer getter", "fitting literal", "Digit", "Int64", null)]
    [InlineData("deconstructed literal", "violating literal", "Ratio", "Int64", null)]
    [InlineData("deconstructed literal", "fitting literal", "Digit", "Int64", null)]
    [InlineData("default entry", "violating literal", "Ratio", "Int32", null)]
    [InlineData("default entry", "violating literal", "Ratio", "Int64", null)]
    [InlineData("default entry", "fitting literal", "Digit", "Int64", null)]
    [InlineData("deconstructed variable", "unproven local", "Ratio", "Int32", null)]
    [InlineData("deconstructed variable", "unproven local", "Ratio", "Int64", null)]
    [InlineData("deconstructed variable", "unproven local", "Pos", "Int64", null)]
    [InlineData("deconstructed variable", "unproven local", "Pos", "Byte", "MIST0272")]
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
            "switch arm" => h.Built.Analyze(new RefinementAnalyzer(), HandBuiltRefinements.Evaluate(new SwitchExpression(
                HandBuiltModel.Node(3), HandBuiltRefinements.Local(h.Int, "n", offset: 3),
                [new SwitchArm(HandBuiltModel.Node(3), new CatchAllPattern(HandBuiltModel.Node(3), h.Int, null), null, value)], union))),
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

    internal static void AssertReportedAtTheValue(IReadOnlyList<Diagnostic> findings, string? expected)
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