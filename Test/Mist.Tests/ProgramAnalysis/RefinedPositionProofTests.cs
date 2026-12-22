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