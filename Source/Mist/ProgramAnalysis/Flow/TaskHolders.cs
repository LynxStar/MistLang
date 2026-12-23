using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Flow;

/// <summary>
/// The holders whose scope awaits the task they hold at its end (structured-concurrency 7.4), rather than the task one
/// initializer gave them. A path that hands the task on, or returns it, leaves nothing owed until another is stored. A task
/// something may have read is owed only while it runs, because its reader saw its fault.
/// </summary>
internal static class TaskHolders
{
    public static HeldTask? Following(LocalDeclarationStatement declaration, object scope)
    {
        var local = declaration.Local;
        if(!Holds(local) || !IsAssigned(local, scope))
        {
            return null;
        }

        return declaration.Initializer is not { } initializer ? Reading(local, scope)
            : IsHandedOn(local, scope) ? Reading(local, scope, IsStarted(initializer))
            : null;
    }

    public static HeldTask? Following(LocalVariable target, Expression element, object scope)
    {
        return Holds(target) ? Reading(target, scope, IsStarted(element)) : null;
    }

    public static bool HoldsFromDeclaration(LocalVariable local)
    {
        return TaskResult.Awaits(local.Type) && !HoldsValueTask(local.Type);
    }

    public static bool HoldsValueTask(IMistType type)
    {
        return TaskResult.IsValueTask(type) || (UnionMembers.Of(type) is { } members && members.Any(HoldsValueTask));
    }

    public static bool IsStarted(Expression value)
    {
        return Operands.Selected(value).All(leaf => leaf is AsyncExpression or AsyncBlockExpression || EndedValues.IsTemporary(leaf));
    }

    public static IEnumerable<(LocalVariable Target, Expression Element)> Elements(TupleDeconstructionStatement deconstruction)
    {
        return Operands.Unwrapped(deconstruction.Initializer) is TupleLiteralExpression tuple && tuple.Elements.Count == deconstruction.Targets.Count
            ? deconstruction.Targets.Zip(tuple.Elements) : [];
    }

    public static bool Names(object node, LocalVariable local)
    {
        return node is LocalReferenceExpression reference && ReferenceEquals(reference.Local, local);
    }

    private static HeldTask? Reading(LocalVariable local, object scope, bool started = true)
    {
        return started && !MayBeRead(local, scope) ? HeldTask.Unread : HoldsValueTask(local.Type) ? null : HeldTask.Read;
    }

    private static bool Holds(LocalVariable local)
    {
        return !local.IsRef && TaskResult.Awaits(local.Type) && !LocalLifetimes.IsTracked(local.Type);
    }

    private static bool IsAssigned(LocalVariable local, object scope)
    {
        return BodyWalker.DescendantsAndSelf(scope).Any(node => node is AssignmentExpression assignment && Names(assignment.Target, local));
    }

    private static bool IsHandedOn(LocalVariable local, object scope)
    {
        return PurityJudge.ScopeNodes(scope).SelectMany(RelevantHandoffs.Of).Any(handoff => Names(handoff.Operands[handoff.Index], local));
    }

    private static bool MayBeRead(LocalVariable local, object scope)
    {
        var settled = new HashSet<object>(ReferenceEqualityComparer.Instance);
        foreach(var node in PurityJudge.ScopeNodes(scope))
        {
            if(node is AssignmentExpression { IsCoalescing: false } assignment && IsStarted(assignment.Value))
            {
                _ = settled.Add(assignment.Target);
            }

            if(node is Expression expression && TaskResult.Dropped(expression) is { } dropped)
            {
                _ = settled.Add(dropped);
            }

            foreach(var (operands, index) in RelevantHandoffs.Of(node))
            {
                _ = settled.Add(Operands.Unwrapped(operands[index]));
            }
        }

        return BodyWalker.DescendantsAndSelf(scope).Any(node => Names(node, local) && !settled.Contains(node));
    }
}