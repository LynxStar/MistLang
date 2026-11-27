using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// Reports what <see cref="LocalOwnership"/> could not infer (ownership-v3 Requirement 13.2), once per local.
/// </summary>
internal sealed class TierInferenceAnalyzer : IProgramAnalyzer
{
    public string Id => "ownership-borrow-checking";

    public void Analyze(AnalysisContext context)
    {
        foreach(var root in context.Bodies)
        {
            var locals = LocalOwnership.For(root.Root);
            foreach(var (local, site, initializer) in locals.Failures)
            {
                context.Report(ProgramAnalysisDiagnostics.NoTierFits, site.Node, [site], new NameValue(local.Name), new NameValue(Reason(locals, local, initializer)));
            }
        }
    }

    private static string Reason(LocalOwnership locals, LocalVariable local, Expression? initializer)
    {
        if(initializer is not null)
        {
            var path = OwnershipFlow.Spelled(initializer) ?? "the field";
            return $"its value '{path}' is an owned field whose holder this body does not track, so it grants no tier. Use the path itself where it is needed, as in '{path}.Member()', take it with ':=', or replace it with '=:'";
        }

        var needed = locals.Of(local);
        return ThisTiers.IsValue(local.Type) && needed <= ThisTier.ReadonlyRef
            ? "its type is a struct, which is lent as a copy, and its lender changes here while it is still used"
            : $"this use needs {ThisTiers.Display(needed)} access, and no tier from owned to readonly ref that its value can grant gives it";
    }
}