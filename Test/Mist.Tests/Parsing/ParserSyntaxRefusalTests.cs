using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Generated;
using Mist.Parsing;
using SourceSpan = Storm.Runtime.SourceSpan;

namespace Mist.Tests.Parsing;

[Trait("Tier", "1")]
public sealed class ParserSyntaxRefusalTests
{
    [Fact]
    public void AResultlessFunctionTypeReportsTheMissingResult()
    {
        var source = new SourceText("probe.mist", "pure func<>");
        var node = new EmptyKeywordFunctionTypeResultlessFunctionTypeNode
        {
            Origin = new ParsedOrigin(source),
            Span = new SourceSpan(0, 11),
        };
        var diagnostics = new DiagnosticBag(PipelineStage.Parsing);

        ParserSyntaxRefusals.Check(node, diagnostics);

        var finding = Assert.Single(diagnostics.Admitted);
        Assert.Same(ProgramModelDiagnostics.FunctionTypeNeedsAResult, finding.Descriptor);
        Assert.Equal(new SourceRange(new SourceIdentity(source), 0, 11), finding.Location);
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    public void MixedLambdaParametersReportOnce(bool firstTyped, bool secondTyped, bool thirdTyped)
    {
        var parameters = Parameters(firstTyped, [Parameter(secondTyped), Parameter(thirdTyped)]);
        var diagnostics = new DiagnosticBag(PipelineStage.Parsing);

        ParserSyntaxRefusals.Check(parameters, diagnostics);

        Assert.Same(ParserDiagnostics.MixedLambdaParameterTyping, Assert.Single(diagnostics.Admitted).Descriptor);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void HomogeneousLambdaParametersAreAccepted(bool typed)
    {
        var diagnostics = new DiagnosticBag(PipelineStage.Parsing);

        ParserSyntaxRefusals.Check(Parameters(typed, [Parameter(typed)]), diagnostics);

        Assert.Empty(diagnostics.Admitted);
    }

    private static LambdaParamListNode Parameters(bool firstTyped, ImmutableArray<LambdaParamNode> rest)
    {
        return new LambdaParamListNode { LambdaParam = Parameter(firstTyped), LambdaParams = rest };
    }

    private static LambdaParamNode Parameter(bool typed)
    {
        return typed ? new TypedLambdaParamLambdaParamNode() : new UntypedLambdaParamLambdaParamNode();
    }
}