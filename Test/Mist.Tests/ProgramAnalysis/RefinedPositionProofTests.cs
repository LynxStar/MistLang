using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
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