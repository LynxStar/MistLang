using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramAnalysis;

/// <summary>
/// The tasks a body creates fresh, so their holder owns them (ownership-v3 Requirement 19.1): an async block and an
/// expression under the <c>async</c> functor make a new task each time they run, and so does a .NET member whose result
/// <see cref="ClrBoundary.OwnsResult"/> admits. A task whose result is an owned value is refused wherever it is made,
/// by <see cref="AsyncResults"/>, by the .NET boundary or by the generic-argument rule, so awaiting one is no second fault.
/// </summary>
internal static class TaskSources
{
    public static bool Fresh(Expression leaf)
    {
        return OwnershipAnalyzer.Unwrapped(leaf) switch
        {
            AsyncBlockExpression or AsyncExpression => true,
            InvocationExpression call => ClrBoundary.OwnsResult(call.Method, call.Type, OwnedSlots.Clones),
            NewExpression creation => ClrBoundary.OwnsResult(creation.Constructor, creation.Type, OwnedSlots.Clones),
            MemberAccessExpression { Member: PropertyResult found } access => ClrBoundary.OwnsResult(found.Property, access.Type, OwnedSlots.Clones),
            _ => false,
        };
    }

    public static bool AwaitsRefused(Expression leaf)
    {
        return OwnershipAnalyzer.Unwrapped(leaf) is InvocationExpression { Method: { } drop } awaited && TaskResult.IsDrop(drop)
            && TaskResult.Dropped(awaited) is { } task && AsyncResults.RefusesTask(task.Type, OwnedSlots.Clones);
    }

    public static bool Consumed(Expression leaf)
    {
        return OwnershipAnalyzer.Unwrapped(leaf) is InvocationExpression { Method: { } drop } && TaskResult.IsDrop(drop)
            && OwnershipAnalyzer.Substructural(drop.DeclaringType!) == SubstructuralDiscipline.Linear;
    }
}