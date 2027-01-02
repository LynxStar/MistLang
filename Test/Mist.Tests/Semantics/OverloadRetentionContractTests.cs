using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed class OverloadRetentionContractTests
{
    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true, false, false, false, "")]
    [InlineData(false, true, true, false, "failed 0,failed 1")]
    [InlineData(false, false, true, true, "failed 0,failed 1,pending 0,withhold")]
    [InlineData(false, false, false, false, "failed 0,failed 1,pending 0,pending 1,report")]
    public void PriorFailureWinsBeforeAnyDependencyIsRead(bool earlier, bool failed, bool pending, bool deferred, string expected)
    {
        var site = new Site(failed, pending);

        Assert.Equal(deferred, OverloadRetention.Retain(earlier, site));
        Assert.Equal(expected, string.Join(',', site.Asked));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void ExplicitChildrenRemainSeparateFromArgumentsAndASinglePendingOccurrenceIsDiscarded(bool earlier)
    {
        var built = new HandBuiltModel();
        var node = HandBuiltModel.Node(11);
        var argument = HandBuiltModel.Literal(built.Type("Int32"));
        var pending = new UnaryExpression(node, UnaryOperatorKind.Negate, new UnresolvedExpression(node), ErrorType.Instance);
        IReadOnlyList<Expression> children = [pending];
        var diagnostics = new DiagnosticBag();
        var choice = new OverloadChoice<Method> { Selected = null, NoArityMatch = true, FailedEarlier = earlier };

        var error = OverloadFailure.Retain(choice, [], [argument], "method 'Run'", node, diagnostics, children);

        Assert.Same(node, error.Node);
        Assert.Same(children, error.Children);
        Assert.Empty(diagnostics.Admitted);
        Assert.Equal(earlier, error.IsReported);
        if(!earlier)
        {
            var occurrence = Assert.IsType<Diagnostic>(error.DeferredDiagnostic);
            Assert.Equal("MIST0385", occurrence.Number.Value);
            Assert.Equal(1, Assert.IsType<QuantityValue>(occurrence.Arguments[1]).Value);
            Assert.True(occurrence.Ordinal > 0);
        }
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(0)]
    [InlineData(2)]
    public void DeferredReportingRequiresExactlyOneOccurrence(int count)
    {
        var node = HandBuiltModel.Node();
        var diagnostics = new DiagnosticBag();

        _ = Assert.Throws<InvalidOperationException>(() => OverloadFailure.Retain([new UnaryExpression(node, UnaryOperatorKind.Negate, new UnresolvedExpression(node), ErrorType.Instance)], node, diagnostics, () =>
        {
            for(var i = 0; i < count; i++)
            {
                diagnostics.Replay(DiagnosticFixtures.Occurrence("MIST0390", DiagnosticSeverity.Error, PipelineStage.SemanticModelConstruction, "No match."));
            }
        }));
    }

    private sealed class Site(bool failed, bool pending) : IOverloadRetentionSite
    {
        public List<string> Asked { get; } = [];
        public int Count => 2;

        public bool Failed(int index)
        {
            Asked.Add($"failed {index}");
            return failed && index == 1;
        }

        public bool NeedsAnalysis(int index)
        {
            Asked.Add($"pending {index}");
            return pending;
        }

        public void Report()
        {
            Asked.Add("report");
        }

        public void WithholdSingleAndDiscard()
        {
            Asked.Add("withhold");
        }
    }
}