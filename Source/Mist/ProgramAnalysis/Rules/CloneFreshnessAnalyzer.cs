using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// An ordinary type's <c>Clone()</c> returns only Fresh values (ownership-v3 Requirement 6.2), whatever its return
/// specifier, so purity and the <c>IClonable</c> slot can trust its result as new.
/// </summary>
internal sealed class CloneFreshnessAnalyzer : IProgramAnalyzer
{
    public string Id => "ownership-borrow-checking";

    public void Analyze(AnalysisContext context)
    {
        var clones = context.Model.Clones;
        var fresh = new FreshReturns(clones);

        foreach(var root in context.Bodies)
        {
            if(root.Member is not Method method || !ReferenceEquals(method.Body, root.Root) || !FreshReturns.Judged(method, clones))
            {
                continue;
            }

            var declaring = method.DeclaringBlock?.ResolvedReceiverType ?? method.DeclaringType!;

            foreach(var (value, reason) in fresh.Unfresh(method))
            {
                context.Report(
                    ProgramAnalysisDiagnostics.CloneReturnNotFresh, value.Node, [value],
                    new NameValue(method.Name), DiagnosticSnapshot.Type(declaring), new NameValue(reason));
            }
        }
    }
}