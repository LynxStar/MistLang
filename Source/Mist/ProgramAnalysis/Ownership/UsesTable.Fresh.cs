using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// Whether every value a body returns is Fresh (ownership-v3 Glossary): a construction, <c>default</c>, an array
/// literal, or the result of a call to a member whose every return is Fresh, which is read from that member's
/// signature and never from its body (Requirement 21.5). A result that may be one of several values is Fresh when
/// each of them is. A body that returns no value proves nothing, and a nested body's returns are its own.
/// </summary>
internal static partial class UsesTable
{
    internal static bool ReturnsFresh(BodyView view)
    {
        if(view.Body is not { } body)
        {
            return false;
        }

        var returned = new List<Expression>();
        var pending = new Stack<object>([body]);

        while(view.Returns is null && pending.TryPop(out var node))
        {
            if(node is ReturnStatement { Value: { } value })
            {
                returned.Add(value);
            }

            foreach(var child in node is LambdaExpression or LocalFunctionStatement or AsyncBlockExpression ? [] : BodyWalker.ChildrenOf(node))
            {
                pending.Push(child);
            }
        }

        if(view.Returns is not null && body is Expression whole)
        {
            returned.Add(whole);
        }

        return returned.Count > 0 && returned.TrueForAll(value => Operands.Selected(value).All(leaf => Creates(leaf, view)));
    }

    private static bool Creates(Expression leaf, BodyView view)
    {
        return Operands.Unwrapped(leaf) switch
        {
            NewExpression or DefaultExpression or ArrayCreationExpression or ArrayLiteralExpression => true,
            CloneExpression copy => IsCloneCall(copy, view) ? CloneOf(copy.Source.Type) is { } clone && view.Signatures.Of(clone).ReturnsFresh : Creates(copy.Source, view),
            InvocationExpression { Method: { } called } => view.Signatures.Of(called).ReturnsFresh,
            _ => false,
        };
    }
}