using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramModel.Construction.Binding;

internal static partial class OverloadFailure
{
    private sealed class RetentionSite(IReadOnlyList<Expression> retained, DiagnosticBag diagnostics, Action report) : IOverloadRetentionSite
    {
        public Diagnostic? Pending { get; private set; }

        public int Count => retained.Count;

        public bool Failed(int index)
        {
            return PriorFailure.Of(retained[index]);
        }

        public bool NeedsAnalysis(int index)
        {
            return FailureDependency.NeedsAnalysis(retained[index]);
        }

        public void Report()
        {
            report();
        }

        public void WithholdSingleAndDiscard()
        {
            var pending = diagnostics.Withhold(report);
            Pending = pending.Occurrences.Single();
            pending.Discard();
        }
    }
}