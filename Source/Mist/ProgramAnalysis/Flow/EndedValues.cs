using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Flow;

internal enum DiscardedLifetime
{
    None,
    Statement,
    Scope,
}

internal readonly record struct DiscardedEnd(Expression Value, bool WhenSelected = false);

internal static class EndedValues
{
    public static Expression? DiscardedBy(object site)
    {
        return site switch
        {
            ExpressionStatement statement => statement.Expression,
            ForStatement loop => loop.Iterator,
            LambdaExpression { Body: null, Result: { } result } lambda when ReturnsNothing(lambda) => result,
            _ => null,
        };
    }

    /// <summary>
    /// An end in place completes a task by blocking, which an async expression lambda must never do: the task
    /// it discards is awaited at the lambda's end instead, and a task inside the discarded value is left alone.
    /// </summary>
    public static Expression? AwaitedBy(FlowGraphs flowGraphs, object site)
    {
        return site is LambdaExpression { IsAsync: true } && DiscardedBy(site) is { } result
            && TaskResult.Awaits(Owed(flowGraphs, result).Type) && Discard(flowGraphs, result) is not DiscardedLifetime.None ? result : null;
    }

    public static IEnumerable<DiscardedEnd> EndingAt(FlowGraphs flowGraphs, object site)
    {
        if(DiscardedBy(site) is not { } discarded || AwaitedBy(flowGraphs, site) is not null)
        {
            return [];
        }

        return site is LambdaExpression { IsAsync: true }
            ? Ending(flowGraphs, discarded).Where(end => !TaskResult.Awaits(Owed(flowGraphs, end.Value).Type))
            : Ending(flowGraphs, discarded, scopeless: site is ForStatement or LambdaExpression);
    }

    public static Expression? DiscardedRoot(object? member, Expression root)
    {
        var setter = member switch
        {
            Property property => property.Setter,
            Indexer indexer => indexer.Setter,
            _ => null,
        };

        return setter is { ExpressionBody: { } body } && ReferenceEquals(body, root) ? root : null;
    }

    /// <summary>
    /// A discarded coalesce ends a fresh left payload only when it passes the presence test.
    /// A loop step, lambda body or setter has no scope to bind a task into.
    /// </summary>
    public static IEnumerable<DiscardedEnd> Ending(FlowGraphs flowGraphs, Expression discarded, bool scopeless = false)
    {
        var lifetime = Discard(flowGraphs, discarded);
        if(lifetime is DiscardedLifetime.Statement || (scopeless && lifetime is DiscardedLifetime.Scope))
        {
            return [new DiscardedEnd(discarded)];
        }

        return lifetime is DiscardedLifetime.None ? Operands.Unwrapped(discarded) switch
        {
            SwitchExpression choice => choice.Arms.SelectMany(arm => Ending(flowGraphs, arm.Result, scopeless)),
            CoalesceExpression coalesce => SelectedEnds(flowGraphs, coalesce.Left).Concat(Ending(flowGraphs, coalesce.Right, scopeless)),
            _ => [],
        } : [];
    }

    private static IEnumerable<DiscardedEnd> SelectedEnds(FlowGraphs flowGraphs, Expression left)
    {
        return Operands.Selected(left)
            .Where(leaf => IsUnheld(flowGraphs, leaf) && Owes(flowGraphs, leaf.Type))
            .Select(leaf => new DiscardedEnd(leaf, WhenSelected: true));
    }

    /// <summary>
    /// A discarded value under the casts that hide what it owes, as a task written as an object does. Such a cast reaches
    /// only a type the value already is, so it cannot fail and the value under it is what a statement ends.
    /// </summary>
    public static Expression Owed(FlowGraphs flowGraphs, Expression discarded)
    {
        if(Owes(flowGraphs, discarded.Type))
        {
            return discarded;
        }

        var operand = discarded switch
        {
            CastExpression { Operator: null } cast => cast.Operand,
            ImplicitConversionExpression { Operator: null } conversion => conversion.Operand,
            AsExpression converted => converted.Operand,
            _ => null,
        };

        return operand is not null && Owed(flowGraphs, operand) is var owed && Owes(flowGraphs, owed.Type) ? owed : discarded;
    }

    public static DiscardedLifetime Discard(FlowGraphs flowGraphs, Expression discarded)
    {
        var expression = Owed(flowGraphs, discarded);
        var unwrapped = Operands.Unwrapped(expression);
        if((expression is AsyncExpression or AsyncBlockExpression || unwrapped is InvocationExpression or ReplaceExpression { IsTake: false, DisplacesLoan: false }
                || YieldedReads.Yields(flowGraphs, unwrapped) || ((unwrapped is SwitchExpression || AwaitsSelection(flowGraphs, unwrapped)) && Operands.Selected(unwrapped).All(leaf => StartsTask(flowGraphs, leaf))))
            && TaskResult.Awaits(expression.Type))
        {
            return DiscardedLifetime.Scope;
        }

        var leaves = unwrapped is CoalesceExpression ? Operands.Selected(unwrapped) : [unwrapped];
        return leaves.All(leaf => IsUnheld(flowGraphs, leaf)) && Owes(flowGraphs, expression.Type)
            ? DiscardedLifetime.Statement
            : DiscardedLifetime.None;
    }

    public static IEnumerable<Expression> AwaitedAtExit(FlowGraphs flowGraphs, Expression discarded)
    {
        if(Discard(flowGraphs, discarded) is DiscardedLifetime.Scope)
        {
            return [Owed(flowGraphs, discarded)];
        }

        return Operands.Unwrapped(discarded) switch
        {
            SwitchExpression choice when TaskResult.Awaits(choice.Type) => choice.Arms.SelectMany(arm => AwaitedAtExit(flowGraphs, arm.Result)),
            CoalesceExpression coalesce when AwaitsSelection(flowGraphs, coalesce) && TaskResult.IsTask(OptionalUnion.InnerType(coalesce.Type) ?? coalesce.Type)
                => SelectedEnds(flowGraphs, coalesce.Left).Select(end => end.Value).Where(leaf => TaskResult.Awaits(leaf.Type)).Concat(AwaitedAtExit(flowGraphs, coalesce.Right)),
            _ => [],
        };
    }

    /// <summary>
    /// Whether nobody else can hold what a discarded task yields. A replaced task may have been awaited in its slot,
    /// and a combinator of <c>Task</c> answers with the results of tasks that still have their own holders.
    /// </summary>
    public static bool OwesResult(FlowGraphs flowGraphs, Expression discarded)
    {
        return !Operands.Selected(discarded).Any(leaf => leaf is ReplaceExpression || YieldedReads.SharesResult(flowGraphs, leaf)
            || (leaf is InvocationExpression { Method.DeclaringType: { } declaring }
                && (declaring.FullyQualifiedName == WellKnownTypes.TaskGeneric.FullyQualifiedName || declaring.FullyQualifiedName == WellKnownTypes.Task.FullyQualifiedName)));
    }

    public static bool IsUnread(FlowGraphs flowGraphs, LocalDeclarationStatement declaration, IEnumerable<object> remainder)
    {
        return IsUnread(flowGraphs, declaration.Local, declaration.Initializer, remainder);
    }

    public static bool IsUnread(FlowGraphs flowGraphs, LocalVariable local, Expression? initial, IEnumerable<object> remainder)
    {
        if(local.IsRef || !TaskResult.IsTask(local.Type) || (initial is not null && !startsOwing(initial)))
        {
            return false;
        }

        var nodes = remainder.SelectMany(BodyWalker.DescendantsAndSelf).ToList();
        var stored = initial is null
            ? nodes.OfType<AssignmentExpression>().Select(SourceWrite.Of).Where(assignment => !assignment.Coalescing && TaskHolders.Names(assignment.Target, local)).ToList() : [];
        var ignored = nodes.SelectMany(node => PassedTasks.PassedBy(flowGraphs, node)).Count(passed => passed.Held is HeldTask.Unread && TaskHolders.Names(passed.Argument, local));
        return stored.TrueForAll(assignment => startsOwing(assignment.Value)) && nodes.Count(node => TaskHolders.Names(node, local)) == stored.Count + ignored;

        bool startsOwing(Expression started)
        {
            return Operands.Unwrapped(started) is InvocationExpression or AsyncExpression or AsyncBlockExpression && OwesResult(flowGraphs, started);
        }
    }

    private static bool AwaitsSelection(FlowGraphs flowGraphs, Expression expression)
    {
        return expression is CoalesceExpression && Operands.Selected(expression).Any(leaf => leaf is InvocationExpression { InAsyncContext: true } || YieldedReads.Yields(flowGraphs, leaf));
    }

    private static bool StartsTask(FlowGraphs flowGraphs, Expression leaf)
    {
        return leaf is AsyncExpression or AsyncBlockExpression || IsUnheld(flowGraphs, leaf);
    }

    private static bool IsUnheld(FlowGraphs flowGraphs, Expression leaf)
    {
        return IsTemporary(leaf) || YieldedReads.Yields(flowGraphs, leaf);
    }

    internal static bool Owes(FlowGraphs flowGraphs, IMistType type)
    {
        return TaskResult.Awaits(type) || EndsAtScopeExit(flowGraphs, type);
    }

    public static bool IsTemporary(Expression value)
    {
        return value is NewExpression or CloneExpression or ReplaceExpression { IsTake: false, DisplacesLoan: false } or ResultPropagationExpression
            or InvocationExpression { Signature.Modifiers.IsRef: not true, Method: not { ReturnsWholeLoan: true } } or VoidLiteralExpression
            || LentValues.IsConversionCall(value);
    }

    public static bool ReturnsNothing(LambdaExpression lambda)
    {
        var result = lambda.Type is IFunctionType function ? function.ReturnType : lambda.Result?.Type ?? lambda.Type;
        return OptionalUnion.IsVoid(lambda.IsAsync ? TaskResult.Of(result) ?? result : result);
    }

    private static bool EndsAtScopeExit(FlowGraphs flowGraphs, IMistType type)
    {
        if(LocalLifetimes.IsTracked(flowGraphs, type))
        {
            return true;
        }

        return UnionMembers.Of(type) is { } members ? members.Any(type => EndsAtScopeExit(flowGraphs, type))
            : (type is TypeParameter parameter && parameter.ConstraintsList.Exists(constraint =>
                constraint is KeywordConstraint { Kind: TypeParameterConstraintKind.Linear or TypeParameterConstraintKind.Relevant }))
            || LocalLifetimes.EndsRelevant(flowGraphs, type);
    }
}