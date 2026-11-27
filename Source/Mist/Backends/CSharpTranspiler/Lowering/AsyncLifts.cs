using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal static class AsyncLifts
{
    public static bool NeedsAwait(object root)
    {
        return Own(root).Any(node => (node is InvocationExpression invocation
                && (AsyncPromotion.IsPromoted(invocation.Method) || TaskResult.Dropped(invocation) is not null))
            || (node is IndexExpression { Slice.Method: { } slice } && AsyncPromotion.IsPromoted(slice)));
    }

    public static bool DiscardsTask(object root)
    {
        return Own(root).Any(node => node is ExpressionStatement statement && DropInsertion.IsDiscardedTask(statement.Expression));
    }

    public static bool ReplacesHeldField(object root)
    {
        return Own(root).Any(node => node is ExpressionStatement { Expression: AssignmentExpression { IsCoalescing: false } assignment }
            && TaskReleases.HeldField(assignment.Target) is not null);
    }

    private static IEnumerable<object> Own(object root)
    {
        var pending = new Stack<object>();
        pending.Push(root);

        while(pending.Count > 0)
        {
            var node = pending.Pop();
            yield return node;

            if(node is LambdaExpression or AsyncExpression { IsLift: true } or AsyncBlockExpression)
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