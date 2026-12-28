using Mist.ProgramModel.Model.Members;
using Mist.ProgramAnalysis.Content;
using System.Collections.Immutable;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// Whether every value a body returns is Fresh (ownership-v3 Glossary). What a called member returns is read from its
/// signature and never from its body (Requirement 21.5), and a body that returns no value proves nothing.
/// </summary>
internal static partial class UsesTable
{
    internal static (bool AllFresh, ImmutableArray<Expression> Unfresh) ReturnFreshness(BodyView view)
    {
        if(view.Body is not { } body)
        {
            return (false, []);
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

        var unfresh = returned.Where(value => !Operands.Selected(value).All(leaf => Creates(leaf, view))).ToImmutableArray();

        return (returned.Count > 0 && unfresh.IsEmpty, unfresh);
    }

    private static bool Creates(Expression leaf, BodyView view)
    {
        var signatures = view.Signatures;

        return Operands.Unwrapped(leaf) switch
        {
            NewExpression or DefaultExpression or ArrayCreationExpression or ArrayLiteralExpression => true,
            CloneExpression copy => IsCloneCall(copy, view) ? CopyCalls.OfOperand(copy.Source.Type) is { } clone && signatures.Of(clone).ReturnsFresh : Creates(copy.Source, view),
            InvocationExpression { Method: { } called } => signatures.Of(called).ReturnsFresh,
            Expression read when AccessorSlot.Of(read).Property is { } property => signatures.OfGetter(property).ReturnsFresh,
            IndexExpression index when new IndexCalls(index).Slice is { } sliced => signatures.Of(sliced).ReturnsFresh,
            IndexExpression index when (new IndexCalls(index).Slicing ?? index.Indexer) is Indexer indexer => signatures.OfGetter(indexer).ReturnsFresh,
            Expression operation when operation is not CompoundAssignmentExpression && AppliedOperator.Of(operation) is { Method: Operator or CastOperator { CopiesClone: false, ClonesThrough: null } } applied
                => signatures.Of(applied.Method).ReturnsFresh,
            _ => false,
        };
    }
}