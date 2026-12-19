using Mist.ProgramModel.Model.Types;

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

        var findings = context.Bodies.SelectMany(root => results.Under(root.Root))
            .SelectMany(body => Reported(body.Member, body.Found))
            .Where(finding => !finding.About.Any(expression => expression.Type is ErrorType || context.HasFailure(expression)));

        foreach(var finding in OwnershipReports.Once(findings))
        {
            if(finding.Related.IsEmpty)
            {
                context.Report(finding.Descriptor, finding.At, finding.About, finding.Args);
            }
            else
            {
                context.ReportRelated(finding.Descriptor, finding.At, finding.About, finding.Related, finding.Args);
            }
        }
    }

    private static IEnumerable<Finding> Reported(object member, BodyFindings found)
    {
        var view = found.View;
        var uses = found.Uses.Where(use => !found.Untiered.Any(untiered => SameRefusal(untiered.Refused, use.Refusal))).ToList();
        var steps = uses.Select(use => (use.Step, At: view.Order(use.Refusal.Use.At)))
            .Concat(found.Rows.Select(row => (row.Step, At: view.Order(row.Refusal.At))))
            .GroupBy(refused => refused.Step, refused => refused.At)
            .OrderBy(step => step.Min())
            .Select(step => step.Key);

        return steps.SelectMany(step => OwnershipReports.Of(step, new StepRefusals(
                [.. uses.Where(use => use.Step == step).Select(use => use.Refusal)],
                [.. found.Rows.Where(row => row.Step == step).Select(row => row.Refusal)]), view, member))
            .Concat(found.Untiered.SelectMany(untiered => OwnershipReports.NoTierFits(untiered.Local, untiered.Refused, view)))
            .Concat(OwnershipReports.CloneReturns(member, found.UnfreshReturns, view));
    }

    private static bool SameRefusal(Refusal untiered, Refusal walked)
    {
        // Lowering a different local can replay this use after inference has saved its first refusal.
        return ReferenceEquals(untiered, walked) || (ReferenceEquals(untiered.Use.At, walked.Use.At)
            && Equals(untiered.Use.For, walked.Use.For) && Equals(untiered.Beside?.For, walked.Beside?.For) && untiered == walked);
    }
}