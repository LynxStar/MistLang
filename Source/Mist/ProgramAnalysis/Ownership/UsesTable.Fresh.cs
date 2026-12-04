using System.Collections.Immutable;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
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
            CloneExpression copy => IsCloneCall(copy, view) ? CloneOf(copy.Source.Type) is { } clone && signatures.Of(clone).ReturnsFresh : Creates(copy.Source, view),
            InvocationExpression { Method: { } called } => signatures.Of(called).ReturnsFresh,
            MemberAccessExpression { Member: PropertyResult { Property: var read } } => signatures.OfGetter(read).ReturnsFresh,
            PropertyReferenceExpression { Property: var read } => signatures.OfGetter(read).ReturnsFresh,
            ExtensionPropertyAccessExpression { Property: var read } => signatures.OfGetter(read).ReturnsFresh,
            IndexExpression { Slice.Method: { } sliced } => signatures.Of(sliced).ReturnsFresh,
            IndexExpression index when(index.Slice?.Indexer ?? index.Indexer) is { } indexer => signatures.OfGetter(indexer).ReturnsFresh,
            BinaryExpression { Operator: { } called } => signatures.Of(called).ReturnsFresh,
            UnaryExpression { Operator: { } called } => signatures.Of(called).ReturnsFresh,
            CastExpression { Operator: { CopiesClone: false, ClonesThrough: null } called } => signatures.Of(called).ReturnsFresh,
            ImplicitConversionExpression { Operator: { CopiesClone: false, ClonesThrough: null } called } => signatures.Of(called).ReturnsFresh,
            _ => false,
        };
    }
}