using Mist.ProgramModel;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis;

internal static partial class LentLocationDecision
{
    /// <summary>
    /// Why a ref struct local declared at <paramref name="index"/> in code that is asynchronous in Mist cannot be held: C# keeps
    /// no ref struct across an await. drop-semantics 4.1 releases a <c>linear</c> or <c>affine</c> one at the end of its scope,
    /// the rest of its block, so that scope may not await at all; a task the block holds or discards completes at the block's
    /// end, before the local in reverse declaration order, so it awaits within the scope. Any other ref struct is refused only
    /// where a statement that awaits, or one after it, reads it. An await in a lambda, a local function or an async block is
    /// that code's own.
    /// </summary>
    public static string? AcrossAwait(IReadOnlyList<Statement> statements, int index)
    {
        return statements[index] is LocalDeclarationStatement { Local: var local } ? AcrossAwait(local, [.. statements.Skip(index + 1)], loops: false) : null;
    }

    public static string? AcrossAwait(ForStatement loop)
    {
        return loop.Initializer is LocalDeclarationStatement { Local: var local }
            ? AcrossAwait(local, [.. new object?[] { loop.Condition, loop.Iterator, loop.Body }.OfType<object>()], loops: true)
            : null;
    }

    private static string? AcrossAwait(LocalVariable local, IReadOnlyList<object> scope, bool loops)
    {
        if(!RefStructs.Is(local.Type))
        {
            return null;
        }

        if(OwnedTypes.DisciplineOf(local.Type) != SubstructuralDiscipline.None)
        {
            return scope.Any(node => Suspends(node) || (node is Statement statement && CompletesAtExit(statement)))
                ? "C# cannot keep a ref struct across an await, and its scope reaches one; end its scope before the await by enclosing the local in a block"
                : null;
        }

        var suspending = loops ? (scope.Any(Suspends) ? 0 : -1) : scope.ToList().FindIndex(Suspends);
        return suspending >= 0 && scope.Skip(suspending).Any(node => Uses(node, local))
            ? "C# cannot keep a ref struct across an await, and it is read in or after one in its scope; end its scope before the await by enclosing the local in a block"
            : null;
    }

    private static bool Uses(object node, LocalVariable local)
    {
        return BodyWalker.DescendantsAndSelf(node).OfType<LocalReferenceExpression>().Any(read => ReferenceEquals(read.Local, local));
    }

    private static bool Suspends(object scoped)
    {
        var pending = new Stack<object>([scoped]);
        while(pending.TryPop(out var node))
        {
            if((node is InvocationExpression { Method: { } method } && TaskResult.IsDrop(method)) || (node is Statement nested && !ReferenceEquals(nested, scoped) && CompletesAtExit(nested))
                || (node is AssignmentExpression { Target: var replaced } && TaskResult.Awaits(replaced.Type)))
            {
                return true;
            }

            if(node is not (LambdaExpression or LocalFunctionStatement or AsyncBlockExpression))
            {
                foreach(var child in BodyWalker.ChildrenOf(node))
                {
                    pending.Push(child);
                }
            }
        }

        return false;
    }

    private static bool CompletesAtExit(Statement statement)
    {
        return statement switch
        {
            LocalDeclarationStatement declaration => TaskResult.Awaits(declaration.Local.Type),
            TupleDeconstructionStatement deconstruction => deconstruction.Targets.Any(target => TaskResult.Awaits(target.Type)),
            ExpressionStatement discarded => TaskResult.Awaits(discarded.Expression.Type),
            _ => false,
        };
    }
}