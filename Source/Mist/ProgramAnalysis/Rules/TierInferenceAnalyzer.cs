using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;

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
            var refused = RefusedLeaves.For(root.Root, context);
            foreach(var (local, site, initializer) in locals.Failures.Where(failure => !refused.Contains(failure.Site)
                && !(failure.Site is InvocationExpression call && ThisTiers.ReceiverOf(call) is { } receiver && refused.Contains(receiver))))
            {
                context.Report(ProgramAnalysisDiagnostics.NoTierFits, site.Node, [site], new NameValue(local.Name), new NameValue(Reason(locals, local, initializer)));
            }
        }
    }

    private static string Reason(LocalOwnership locals, LocalVariable local, Expression? initializer)
    {
        if(locals.Unproven(local) is { } source)
        {
            return $"the compiler cannot prove who owns its value, {Described(locals, source)}, so the local would be a shared reference, which an owned value never is. Give it an owned value, such as a construction, a clone or a call returning owned";
        }

        if(initializer is not null)
        {
            var path = OwnershipFlow.Spelled(initializer) ?? "the field";
            return $"its value '{path}' is an owned field whose holder this body does not track, so it grants no tier. Use the path itself where it is needed, as in '{path}.Member()', take it with ':=', or replace it with '=:'";
        }

        var needed = locals.Of(local);
        return Needed(local, needed);
    }

    private static string Described(LocalOwnership locals, Expression source)
    {
        return OwnershipAnalyzer.Unwrapped(source) switch
        {
            NewExpression creation => $"a construction of '{creation.Type.Name}' whose constructor lets 'this' escape",
            LocalReferenceExpression { Local: var bound } when locals.IsPatternVariable(bound) => $"the pattern variable '{bound.Name}'",
            LocalReferenceExpression { Local: var bound } => $"'{bound.Name}', which holds it at no tier",
            InvocationExpression { Method: { } callee } when TaskResult.IsDrop(callee) => "the result of awaiting a task, which another holder may await again",
            InvocationExpression { Method: { } callee } => $"the result of '{callee.Name}'",
            FieldReferenceExpression { Field: var field } => $"the field '{field.Name}'",
            MemberAccessExpression { Member: FieldResult { Field: var field } } => $"the field '{field.Name}'",
            _ => "this value",
        };
    }

    private static string Needed(LocalVariable local, ThisTier needed)
    {
        return ThisTiers.IsValue(local.Type) && needed <= ThisTier.ReadonlyRef
            ? "its type is a struct, which is lent as a copy, and its lender changes here while it is still used"
            : $"this use needs {ThisTiers.Display(needed)} access, and no tier from owned to readonly ref that its value can grant gives it";
    }
}