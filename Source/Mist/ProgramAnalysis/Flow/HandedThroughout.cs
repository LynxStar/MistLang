using Mist.ProgramModel;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Flow;

/// <summary>
/// Whether a body hands a value on along every path to its end: in a statement every path runs, with no choice inside it,
/// before any statement that can leave early. A relevant value's drop may run more than once, so where this cannot be
/// shown, releasing the value again at the end costs a second release and never a missing one.
/// </summary>
internal static class HandedThroughout
{
    public static bool Holds(Block body, Func<Statement, bool> moves)
    {
        foreach(var statement in body.Statements)
        {
            var nodes = Unnested(statement).ToList();
            if(statement is ExpressionStatement or LocalDeclarationStatement or ReturnStatement && !nodes.Exists(Chooses) && moves(statement))
            {
                return true;
            }

            if(nodes.Exists(node => node is ReturnStatement or BreakStatement))
            {
                return false;
            }
        }

        return false;
    }

    public static bool HandsOn(FlowGraphs flowGraphs, Block body, Property property)
    {
        var endsOnEveryPath = LocalLifetimes.IsTracked(flowGraphs, property.Type) || TaskResult.Awaits(property.Type)
            || OwnedTypes.DisciplineOf(property.Type) is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Relevant;

        var lendsArguments = property.Getter is null or { IsAuto: true }
            && (LocalLifetimes.IsRelevant(flowGraphs, property.Type) || OwnedTypes.DisciplineOf(property.Type) is SubstructuralDiscipline.Relevant);

        return ReadsStorage(property.Getter, onEveryPath: endsOnEveryPath) && (endsOnEveryPath ? Holds(body, moves) : body.Statements.Any(moves));

        bool moves(Statement statement)
        {
            return Unnested(statement).Any(node => (node is ReturnStatement || !lendsArguments) && PurityJudge.Moves(flowGraphs, node, named));
        }

        bool named(Expression candidate)
        {
            return candidate switch
            {
                PropertyReferenceExpression reference => ReferenceEquals(reference.Property, property),
                MemberAccessExpression { Receiver: ThisExpression, Member: PropertyResult found } => ReferenceEquals(found.Property, property),
                _ => false,
            };
        }
    }

    private static bool ReadsStorage(PropertyAccessor? getter, bool onEveryPath)
    {
        if(getter is null or { IsAuto: true })
        {
            return true;
        }

        if(!onEveryPath)
        {
            return new object?[] { getter.Body, getter.ExpressionBody }.OfType<object>().SelectMany(Unnested).Any(node => node is BackingFieldReferenceExpression);
        }

        return getter.Body is { } body
            ? Unnested(body).OfType<ReturnStatement>().ToList() is { Count: > 0 } returns && returns.TrueForAll(returned => returned.Value is BackingFieldReferenceExpression)
            : getter.ExpressionBody is BackingFieldReferenceExpression;
    }

    private static bool Chooses(object node)
    {
        return node is SwitchExpression or CoalesceExpression or BinaryExpression { OperatorKind: BinaryOperatorKind.LogicalAnd or BinaryOperatorKind.LogicalOr }
            or MemberAccessExpression { IsConditional: true } or AssignmentExpression { IsCoalescing: true };
    }

    private static IEnumerable<object> Unnested(object root)
    {
        var pending = new Stack<object>();
        pending.Push(root);

        while(pending.Count > 0)
        {
            var node = pending.Pop();
            yield return node;

            if(node is LambdaExpression or LocalFunctionStatement or AsyncBlockExpression)
            {
                continue;
            }

            foreach(var child in BodyWalker.ChildrenOf(node))
            {
                pending.Push(child);
            }
        }
    }
}