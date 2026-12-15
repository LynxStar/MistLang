using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ContextAnalyzerExchangeTests
{
    [Theory]
    [InlineData("swap", true, true, 2)]
    [InlineData("swap", false, true, 1)]
    [InlineData("replace", true, false, 1)]
    [InlineData("replace", false, true, 0)]
    [InlineData("take", true, false, 1)]
    [InlineData("take", false, false, 0)]
    public void AnExchangeCannotOverwriteAContextBinding(string kind, bool leftBound, bool rightBound, int refused)
    {
        var model = new HandBuiltModel();
        var type = model.Type("Int32");
        var left = new LocalReferenceExpression(HandBuiltModel.Node(10), new LocalVariable("left", type) { IsContextBound = leftBound });
        var right = new LocalReferenceExpression(HandBuiltModel.Node(20), new LocalVariable("right", type) { IsContextBound = rightBound });
        Expression exchange = kind switch
        {
            "swap" => new SwapExpression(HandBuiltModel.Node(), left, right, model.Type("Void")),
            "replace" => new ReplaceExpression(HandBuiltModel.Node(), left, right, type),
            _ => new ReplaceExpression(HandBuiltModel.Node(), left, new DefaultExpression(HandBuiltModel.Node(), type), type, isTake: true),
        };
        var findings = model.Analyze(new ContextAnalyzer(), HandBuiltModel.Block(new ExpressionStatement(exchange)));
        var locations = findings.Select(finding => Assert.IsType<SourceRange>(finding.Location).Offset);

        Assert.Equal(refused, findings.Count);
        Assert.All(findings, finding => Assert.Equal("MIST0132", finding.Number.Value));
        Assert.Equal(
            (leftBound, rightBound && kind == "swap"),
            (locations.Contains(10), locations.Contains(20)));
    }
}