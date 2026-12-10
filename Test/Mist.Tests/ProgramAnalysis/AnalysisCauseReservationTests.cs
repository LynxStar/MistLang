using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class AnalysisCauseReservationTests
{
    [Fact]
    public void AdmittedCauseKeepsItsIdentityWithoutBeingPublishedAgain()
    {
        var bag = new DiagnosticBag();
        var context = new HandBuiltModel().Context(new CastAnalyzer(), bag);
        var cause = Cause();
        var lookalike = Cause();
        bag.Add(cause);
        bag.Add(lookalike);
        var originalOrdinal = cause.Ordinal;

        Report(context, cause, 0);

        Assert.Equal(1, originalOrdinal);
        Assert.Equal(originalOrdinal, cause.Ordinal);
        Assert.Collection(bag.Admitted,
            occurrence => Assert.Same(cause, occurrence),
            occurrence => Assert.Same(lookalike, occurrence),
            wrapper => AssertWrapper(wrapper, 3, originalOrdinal, cause));
    }

    [Fact]
    public void UnadmittedCauseReceivesOneHiddenOrdinalSharedByItsWrappers()
    {
        var bag = new DiagnosticBag();
        var context = new HandBuiltModel().Context(new CastAnalyzer(), bag);
        var cause = Cause();
        var lookalike = Cause();
        bag.Add(lookalike);
        Assert.Equal(0, cause.Ordinal);

        Report(context, cause, 0);
        var reservedOrdinal = cause.Ordinal;
        Report(context, cause, 1);

        Assert.Equal(2, reservedOrdinal);
        Assert.Equal(reservedOrdinal, cause.Ordinal);
        Assert.Collection(bag.Admitted,
            occurrence => Assert.Same(lookalike, occurrence),
            wrapper => AssertWrapper(wrapper, 3, reservedOrdinal, cause),
            wrapper => AssertWrapper(wrapper, 4, reservedOrdinal, cause));
    }

    private static Diagnostic Cause()
    {
        return DiagnosticFactory.Create(ProgramAnalysisDiagnostics.NotDefaultable,
            DiagnosticHelper.ResolveLocation(HandBuiltModel.Node(0, "clone.mist")),
            PipelineStage.Analysis, [new TypeValue("Probe.Mate", "Mate")]).Occurrence;
    }

    private static void Report(AnalysisContext context, Diagnostic cause, int offset)
    {
        context.ReportCaused(ProgramAnalysisDiagnostics.CloneConversionDoesNotHold,
            HandBuiltModel.Node(offset, "use.mist"), [], cause,
            new TypeValue("Probe.Source", "Source"), new TypeValue("Probe.Target", "Target"),
            new SymbolValue("Probe.Source.Clone", "Source.Clone"), new TypeValue("Probe.Target", "Target"),
            new NameValue("Mate"));
    }

    private static void AssertWrapper(Diagnostic wrapper, int ordinal, int causeOrdinal, Diagnostic cause)
    {
        Assert.Equal(ProgramAnalysisDiagnostics.CloneConversionDoesNotHold.Number, wrapper.Number);
        Assert.Equal(ordinal, wrapper.Ordinal);
        Assert.Equal(causeOrdinal, wrapper.Cause);
        Assert.Equal("use.mist", wrapper.Location.Path);
        Assert.DoesNotContain(cause.Message, wrapper.Message);
    }
}