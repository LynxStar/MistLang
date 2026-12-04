using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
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
            _ => null,
        };
    }

    public static DiscardedLifetime Discard(Expression expression)
    {
        if(expression is InvocationExpression or AsyncExpression or AsyncBlockExpression && TaskResult.Awaits(expression.Type))
        {
            return DiscardedLifetime.Scope;
        }

        return Operands.Unwrapped(expression) is ReplaceExpression { IsTake: false }
                or InvocationExpression { Signature.Modifiers.IsRef: not true }
            && (TaskResult.Awaits(expression.Type) || EndsAtScopeExit(expression.Type))
            ? DiscardedLifetime.Statement
            : DiscardedLifetime.None;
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