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

internal static class EndedValues
{
    public static Expression? DiscardedBy(object site)
    {
        return site switch
        {
            ExpressionStatement statement => statement.Expression,
            ForStatement loop => loop.Iterator,
            LambdaExpression { Body: null, Result: { } result, IsAsync: false } lambda when ReturnsNothing(lambda) => result,
            _ => null,
        };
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
    /// A discarded switch hands each arm its own end, because its arms run as statements; a coalesce of
    /// temporaries is ended whole, since its left operand is also the test of which operand is the value, and one
    /// whose left operand is named ends only its right one, which runs only where the left is absent. A loop's
    /// step, a lambda's body and a setter's have no scope to bind a task into, so they end one where it stands.
    /// </summary>
    public static IEnumerable<Expression> Ending(Expression discarded, bool scopeless = false)
    {
        var lifetime = Discard(discarded);
        if(lifetime is DiscardedLifetime.Statement || (scopeless && lifetime is DiscardedLifetime.Scope))
        {
            return [discarded];
        }

        return lifetime is DiscardedLifetime.None ? Operands.Unwrapped(discarded) switch
        {
            SwitchExpression choice => choice.Arms.SelectMany(arm => Ending(arm.Result, scopeless)),
            CoalesceExpression coalesce when !Operands.Selected(coalesce.Left).All(IsTemporary) => Ending(coalesce.Right, scopeless),
            _ => [],
        } : [];
    }

    public static DiscardedLifetime Discard(Expression expression)
    {
        var unwrapped = Operands.Unwrapped(expression);
        if((expression is AsyncExpression or AsyncBlockExpression || unwrapped is InvocationExpression or ReplaceExpression { IsTake: false }
                || (unwrapped is SwitchExpression && Operands.Selected(unwrapped).All(leaf => leaf is AsyncExpression or AsyncBlockExpression || IsTemporary(leaf))))
            && TaskResult.Awaits(expression.Type))
        {
            return DiscardedLifetime.Scope;
        }

        var leaves = unwrapped is CoalesceExpression ? Operands.Selected(unwrapped) : [unwrapped];
        return leaves.All(IsTemporary) && (TaskResult.Awaits(expression.Type) || EndsAtScopeExit(expression.Type))
            ? DiscardedLifetime.Statement
            : DiscardedLifetime.None;
    }

    public static bool IsTemporary(Expression value)
    {
        return value is NewExpression or CloneExpression or ReplaceExpression { IsTake: false } or ResultPropagationExpression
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
            || (PurityJudge.DefinitionOf(type) is ConcreteType { Discipline: SubstructuralDiscipline.Relevant }
                && PurityJudge.Drops(type, awaitable: false).Any());
    }
}