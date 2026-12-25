using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ExchangeWriteTests
{
    private readonly HandBuiltRefinements h = new();
    private readonly LocalVariable a;
    private readonly LocalVariable b;

    public ExchangeWriteTests()
    {
        a = new LocalVariable("a", h.Int);
        b = new LocalVariable("b", h.Int);
    }

    [Theory]
    [InlineData("swapped")]
    [InlineData("replaced")]
    [InlineData("taken-from")]
    public void AnExchangeReadsItsLocationsSoAnUnassignedOneIsRefused(string form)
    {
        var findings = h.Built.Analyze(new DefiniteAssignmentAnalyzer(), HandBuiltModel.Block(
            new LocalDeclarationStatement(a, null), new LocalDeclarationStatement(b, h.Literal(1L)), Exchange(form)));

        Assert.Equal("MIST0220", Assert.Single(findings).Number.Value);
    }

    [Fact]
    public void ATakeReadsOnlyItsSourceAndAssignsItsReceiver()
    {
        var after = new LocalVariable("after", h.Int);

        var findings = h.Built.Analyze(new DefiniteAssignmentAnalyzer(), HandBuiltModel.Block(
            new LocalDeclarationStatement(a, h.Literal(1L)), new LocalDeclarationStatement(b, null),
            Exchange("taken-from"), new LocalDeclarationStatement(after, HandBuiltRefinements.Read(b))));

        Assert.Empty(findings);
    }

    [Theory]
    [InlineData("swapped", "swapped")]
    [InlineData("replaced", "replaced")]
    [InlineData("taken-from", "taken from")]
    public void AnExchangeOfAReadonlyLocalIsRefusedAsAWrite(string form, string action)
    {
        var fixedLocal = new LocalVariable("a", h.Int) { IsReadonly = true };
        var exchange = Exchange(form, fixedLocal);

        var finding = Assert.Single(h.Built.Analyze(new PositionAnalyzer(), HandBuiltModel.Block(
            new LocalDeclarationStatement(fixedLocal, h.Literal(1L)), new LocalDeclarationStatement(b, h.Literal(2L)), exchange)));

        Assert.Equal("MIST0207", finding.Number.Value);
        Assert.Contains($"cannot be {action}", finding.Message, StringComparison.Ordinal);
    }

    private ExpressionStatement Exchange(string form, LocalVariable? written = null)
    {
        var location = HandBuiltRefinements.Read(written ?? a);
        Expression exchange = form switch
        {
            "swapped" => new SwapExpression(HandBuiltModel.Node(), location, HandBuiltRefinements.Read(b), h.Built.Type("Void")),
            "replaced" => new ReplaceExpression(HandBuiltModel.Node(), location, h.Literal(3L), h.Int),
            _ => HandBuiltRefinements.Assign(HandBuiltRefinements.Read(b),
                new ReplaceExpression(HandBuiltModel.Node(), location, new DefaultExpression(HandBuiltModel.Node(), h.Int), h.Int, isTake: true)),
        };
        return Run(exchange);
    }

    private static ExpressionStatement Run(Expression expression)
    {
        return new ExpressionStatement(expression);
    }
}