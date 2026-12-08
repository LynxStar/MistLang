using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

internal enum TaskHomeKind
{
    Now,
    Holder,
    Block,
    Escapes,
}

internal sealed record TaskHome(TaskHomeKind Kind, object? At, LocalVariable? Holder = null);

internal sealed record TaskSplit(TupleDeconstructionStatement Statement, int Index);

/// <summary>
/// Where a task that an expression yields is held until it completes (ownership-v3 Requirement 12.2). The climb passes
/// only through parents that forward the same task: a conversion with no operator, a suppression, a selection, and an
/// element of the array a <c>Task.WhenAll</c> waits on. The task is completed now by an await of it, or by a sync context
/// settling a producer it does not suppress; held by a non-<c>ref</c> local it initializes, is assigned to or is split
/// into, or by the pattern variable that takes it, while a test or a switch that only lends it leaves it with the local it tests; awaited at the end of its block when it is discarded where tasks are not awaited at once; and anywhere else it
/// escapes the body's view, whether returned, stored, passed or put in a value. A home's node is the await or the settled
/// producer, the declaration, assignment or split that stores the task, the block whose exit awaits it, or what takes it.
/// </summary>
internal static class TaskHomes
{
    public static TaskHome Of(Expression task, IReadOnlyDictionary<object, object> parents)
    {
        var current = task;
        var suppressed = false;

        while(Forwarding(current, parents) is var (next, suppresses))
        {
            suppressed |= suppresses;
            current = next;
        }

        if(!parents.TryGetValue(current, out var parent))
        {
            return new TaskHome(TaskHomeKind.Escapes, null);
        }

        if(parent is MemberAccessExpression access && parents.TryGetValue(access, out var call) && call is InvocationExpression awaited
            && ReferenceEquals(TaskResult.Dropped(awaited), current))
        {
            return new TaskHome(TaskHomeKind.Now, awaited);
        }

        if(!suppressed && task is InvocationExpression { InAsyncContext: false })
        {
            return new TaskHome(TaskHomeKind.Now, task);
        }

        return parent switch
        {
            IsPatternExpression { Pattern: TypeTestPattern { Binding: { IsRef: false } bound } pattern } test when ReferenceEquals(test.Scrutinee, current) && TaskResult.Awaits(bound.Type)
                => current is LocalReferenceExpression { Local: var tested } && !pattern.MovesScrutinee ? new TaskHome(TaskHomeKind.Holder, test, tested) : new TaskHome(TaskHomeKind.Holder, pattern, bound),
            SwitchExpression { Scrutinee: LocalReferenceExpression { Local: { IsRef: false } tested } } selection when ReferenceEquals(selection.Scrutinee, current)
                && TaskResult.Awaits(tested.Type) && selection.Arms.All(arm => arm.Pattern is not TypeTestPattern { MovesScrutinee: true } and not TuplePattern { MovesScrutinee: true })
                => new TaskHome(TaskHomeKind.Holder, selection, tested),
            LocalDeclarationStatement { Local: { IsRef: false } local } declaration when ReferenceEquals(declaration.Initializer, current) && TaskResult.Awaits(local.Type)
                => new TaskHome(TaskHomeKind.Holder, declaration, local),
            AssignmentExpression { Target: LocalReferenceExpression { Local: { IsRef: false } local } } assignment
                when ReferenceEquals(assignment.Value, current) && TaskResult.Awaits(local.Type) => new TaskHome(TaskHomeKind.Holder, assignment, local),
            TupleLiteralExpression literal when Split(literal, current, parents) is var (split, target) => new TaskHome(TaskHomeKind.Holder, split, target),
            ExpressionStatement statement when Enclosing(statement, parents) is { } block => new TaskHome(TaskHomeKind.Block, block),
            _ => new TaskHome(TaskHomeKind.Escapes, parent),
        };
    }

    private static (Expression Next, bool Suppresses)? Forwarding(Expression current, IReadOnlyDictionary<object, object> parents)
    {
        if(!parents.TryGetValue(current, out var parent))
        {
            return null;
        }

        return parent switch
        {
            AsyncExpression { IsLift: false } suppression => (suppression, true),
            ImplicitConversionExpression { Operator: null } conversion when TaskResult.Awaits(conversion.Type) => (conversion, false),
            CastExpression { Operator: null } cast when TaskResult.Awaits(cast.Type) => (cast, false),
            AsExpression converted when TaskResult.Awaits(converted.Type) => (converted, false),
            SwitchArm arm when ReferenceEquals(arm.Result, current) && parents.TryGetValue(arm, out var choice) && choice is SwitchExpression selection
                && TaskResult.Awaits(selection.Type) => (selection, false),
            CoalesceExpression coalesce when TaskResult.Awaits(coalesce.Type) => (coalesce, false),
            ArrayLiteralExpression literal when WhenAll(literal, parents) is { } all => (all, false),
            _ => null,
        };
    }

    private static InvocationExpression? WhenAll(Expression literal, IReadOnlyDictionary<object, object> parents)
    {
        object current = literal;

        while(parents.TryGetValue(current, out var parent))
        {
            switch(parent)
            {
                case ImplicitConversionExpression { Operator: null } or CastExpression { Operator: null }:
                    current = parent;
                    continue;
                case InvocationExpression { Method: { Name: "WhenAll", ParametersList.Count: 1 } method } call
                    when call.Arguments.Count == 1 && ReferenceEquals(call.Arguments[0], current) && IsTask(method.DeclaringType):
                    return call;
            }

            return null;
        }

        return null;
    }

    private static bool IsTask(MemberType? declaring)
    {
        return declaring is not null && (declaring.FullyQualifiedName == WellKnownTypes.TaskGeneric.FullyQualifiedName
            || declaring.FullyQualifiedName == WellKnownTypes.Task.FullyQualifiedName);
    }

    private static (TaskSplit Split, LocalVariable Target)? Split(TupleLiteralExpression literal, Expression element, IReadOnlyDictionary<object, object> parents)
    {
        var index = -1;

        for(var i = 0; i < literal.Elements.Count; i++)
        {
            if(ReferenceEquals(literal.Elements[i], element))
            {
                index = i;
            }
        }

        return index >= 0 && parents.TryGetValue(literal, out var parent) && parent is TupleDeconstructionStatement split
            && ReferenceEquals(split.Initializer, literal) && index < split.Targets.Count && split.Targets[index] is { IsRef: false } target
            && TaskResult.Awaits(target.Type)
            ? (new TaskSplit(split, index), target)
            : null;
    }

    private static Block? Enclosing(object node, IReadOnlyDictionary<object, object> parents)
    {
        while(parents.TryGetValue(node, out var parent))
        {
            if(parent is Block block)
            {
                return block;
            }

            node = parent;
        }

        return null;
    }

    public static bool IsLinear(IMistType holder)
    {
        return OwnedTypes.DisciplineOf(holder) == SubstructuralDiscipline.Linear;
    }
}