using Mist.ProgramAnalysis.Flow;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// Reports what <see cref="OwnershipResults"/> holds for the bodies in scope, and judges nothing: the check has
/// already run, once for the compile, and this only turns each body's findings into diagnostics. A finding is
/// handed to <see cref="AnalysisContext.Report"/> with the operand it is about, so one that stands on an
/// expression the binder or an earlier rule refused is not reported again.
/// </summary>
internal sealed class OwnershipCheckAnalyzer : IProgramAnalyzer
{
    public string Id => "ownership-borrow-checking";

    public void Analyze(AnalysisContext context)
    {
        var results = OwnershipResults.Of(context);

        foreach(var root in context.Bodies)
        {
            foreach(var (member, found) in results.Under(root.Root))
            {
                foreach(var finding in OwnershipReports.Once(Reported(member, found)))
                {
                    context.Report(finding.Descriptor, finding.At, finding.About, finding.Args);
                }
            }
        }
    }

    private static IEnumerable<Finding> Reported(object member, BodyFindings found)
    {
        var view = found.View;
        var steps = found.Uses.Select(use => (use.Step, At: view.Order(use.Refusal.Use.At)))
            .Concat(found.Rows.Select(row => (row.Step, At: view.Order(row.Refusal.At))))
            .GroupBy(refused => refused.Step, refused => refused.At)
            .OrderBy(step => step.Min())
            .Select(step => step.Key);

        return steps.SelectMany(step => OwnershipReports.Of(step, Refused(step, found), view, member))
            .Concat(found.Untiered.SelectMany(untiered => OwnershipReports.NoTierFits(untiered.Local, untiered.Refused, view)))
            .Concat(OwnershipReports.CloneReturns(member, found.UnfreshReturns, view));
    }

    private static StepRefusals Refused(FlowStep step, BodyFindings found)
    {
        return new StepRefusals(
            [.. found.Uses.Where(use => use.Step == step).Select(use => use.Refusal)],
            [.. found.Rows.Where(row => row.Step == step).Select(row => row.Refusal)]);
    }
}