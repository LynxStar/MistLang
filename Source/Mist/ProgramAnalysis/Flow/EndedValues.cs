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
    public static Expression? AwaitedBy(object site)
    {
        return site is LambdaExpression { IsAsync: true } && DiscardedBy(site) is { } result
            && TaskResult.Awaits(Owed(result).Type) && Discard(result) is not DiscardedLifetime.None ? result : null;
    }

    public static IEnumerable<DiscardedEnd> EndingAt(object site)
    {
        if(DiscardedBy(site) is not { } discarded || AwaitedBy(site) is not null)
        {
            return [];
        }

        return site is LambdaExpression { IsAsync: true }
            ? Ending(discarded).Where(end => !TaskResult.Awaits(Owed(end.Value).Type))
            : Ending(discarded, scopeless: site is ForStatement or LambdaExpression);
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
    public static IEnumerable<DiscardedEnd> Ending(Expression discarded, bool scopeless = false)
    {
        var lifetime = Discard(discarded);
        if(lifetime is DiscardedLifetime.Statement || (scopeless && lifetime is DiscardedLifetime.Scope))
        {
            return [new DiscardedEnd(discarded)];
        }

        return lifetime is DiscardedLifetime.None ? Operands.Unwrapped(discarded) switch
        {
            SwitchExpression choice => choice.Arms.SelectMany(arm => Ending(arm.Result, scopeless)),
            CoalesceExpression coalesce => SelectedEnds(coalesce.Left).Concat(Ending(coalesce.Right, scopeless)),
            _ => [],
        } : [];
    }

    private static IEnumerable<DiscardedEnd> SelectedEnds(Expression left)
    {
        return Operands.Selected(left)
            .Where(leaf => IsUnheld(leaf) && Owes(leaf.Type))
            .Select(leaf => new DiscardedEnd(leaf, WhenSelected: true));
    }

    /// <summary>
    /// A discarded value under the casts that hide what it owes, as a task written as an object does. Such a cast reaches
    /// only a type the value already is, so it cannot fail and the value under it is what a statement ends.
    /// </summary>
    public static Expression Owed(Expression discarded)
    {
        if(Owes(discarded.Type))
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

        return operand is not null && Owed(operand) is var owed && Owes(owed.Type) ? owed : discarded;
    }

    public static DiscardedLifetime Discard(Expression discarded)
    {
        var expression = Owed(discarded);
        var unwrapped = Operands.Unwrapped(expression);
        if((expression is AsyncExpression or AsyncBlockExpression || unwrapped is InvocationExpression or ReplaceExpression { IsTake: false, DisplacesLoan: false }
                || YieldedReads.Yields(unwrapped) || ((unwrapped is SwitchExpression || AwaitsSelection(unwrapped)) && Operands.Selected(unwrapped).All(StartsTask)))
            && TaskResult.Awaits(expression.Type))
        {
            return DiscardedLifetime.Scope;
        }

        var leaves = unwrapped is CoalesceExpression ? Operands.Selected(unwrapped) : [unwrapped];
        return leaves.All(IsUnheld) && Owes(expression.Type)
            ? DiscardedLifetime.Statement
            : DiscardedLifetime.None;
    }

    public static IEnumerable<Expression> AwaitedAtExit(Expression discarded)
    {
        if(Discard(discarded) is DiscardedLifetime.Scope)
        {
            return [Owed(discarded)];
        }

        return Operands.Unwrapped(discarded) switch
        {
            SwitchExpression choice when TaskResult.Awaits(choice.Type) => choice.Arms.SelectMany(arm => AwaitedAtExit(arm.Result)),
            CoalesceExpression coalesce when AwaitsSelection(coalesce) && TaskResult.IsTask(OptionalUnion.InnerType(coalesce.Type) ?? coalesce.Type)
                => SelectedEnds(coalesce.Left).Select(end => end.Value).Where(leaf => TaskResult.Awaits(leaf.Type)).Concat(AwaitedAtExit(coalesce.Right)),
            _ => [],
        };
    }

    /// <summary>
    /// Whether nobody else can hold what a discarded task yields. A replaced task may have been awaited in its slot,
    /// and a combinator of <c>Task</c> answers with the results of tasks that still have their own holders.
    /// </summary>
    public static bool OwesResult(Expression discarded)
    {
        return !Operands.Selected(discarded).Any(leaf => leaf is ReplaceExpression || YieldedReads.SharesResult(leaf)
            || (leaf is InvocationExpression { Method.DeclaringType: { } declaring }
                && (declaring.FullyQualifiedName == WellKnownTypes.TaskGeneric.FullyQualifiedName || declaring.FullyQualifiedName == WellKnownTypes.Task.FullyQualifiedName)));
    }

    public static bool IsUnread(LocalDeclarationStatement declaration, IEnumerable<object> remainder)
    {
        return IsUnread(declaration.Local, declaration.Initializer, remainder);
    }

    public static bool IsUnread(LocalVariable local, Expression? initial, IEnumerable<object> remainder)
    {
        if(local.IsRef || !TaskResult.IsTask(local.Type) || (initial is not null && !startsOwing(initial)))
        {
            return false;
        }

        var nodes = remainder.SelectMany(BodyWalker.DescendantsAndSelf).ToList();
        var stored = initial is null
            ? nodes.OfType<AssignmentExpression>().Where(assignment => !assignment.IsCoalescing && TaskHolders.Names(assignment.Target, local)).ToList() : [];
        var ignored = nodes.SelectMany(PassedTasks.PassedBy).Count(passed => passed.Held is HeldTask.Unread && TaskHolders.Names(passed.Argument, local));
        return stored.TrueForAll(assignment => startsOwing(assignment.Value)) && nodes.Count(node => TaskHolders.Names(node, local)) == stored.Count + ignored;

        static bool startsOwing(Expression started)
        {
            return Operands.Unwrapped(started) is InvocationExpression or AsyncExpression or AsyncBlockExpression && OwesResult(started);
        }
    }

    private static bool AwaitsSelection(Expression expression)
    {
        return expression is CoalesceExpression && Operands.Selected(expression).Any(leaf => leaf is InvocationExpression { InAsyncContext: true } || YieldedReads.Yields(leaf));
    }

    private static bool StartsTask(Expression leaf)
    {
        return leaf is AsyncExpression or AsyncBlockExpression || IsUnheld(leaf);
    }

    private static bool IsUnheld(Expression leaf)
    {
        return IsTemporary(leaf) || YieldedReads.Yields(leaf);
    }

    internal static bool Owes(IMistType type)
    {
        return TaskResult.Awaits(type) || EndsAtScopeExit(type);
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

    private static bool EndsAtScopeExit(IMistType type)
    {
        if(LocalLifetimes.IsTracked(type))
        {
            return true;
        }

        return UnionMembers.Of(type) is { } members ? members.Any(EndsAtScopeExit)
            : (type is TypeParameter parameter && parameter.ConstraintsList.Exists(constraint =>
                constraint is KeywordConstraint { Kind: TypeParameterConstraintKind.Linear or TypeParameterConstraintKind.Relevant }))
            || LocalLifetimes.EndsRelevant(type);
    }
}