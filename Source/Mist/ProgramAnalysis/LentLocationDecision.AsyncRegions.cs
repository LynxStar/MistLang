using Mist.ProgramModel;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis;

internal static partial class LentLocationDecision
{
    /// <summary>
    /// Why a <c>linear</c> or <c>affine</c> ref struct local declared at <paramref name="index"/> in code that is asynchronous in
    /// Mist cannot be held: the rest of its block, its scope, awaits. drop-semantics 4.1 releases it at the end of that scope,
    /// and C# holds no ref struct across an await. A task the block holds or discards completes at the block's end, before the
    /// local in reverse declaration order, so it awaits within the scope; an await in a lambda, a local function or an async
    /// block is that code's own.
    /// </summary>
    public static string? AcrossAwait(IReadOnlyList<Statement> statements, int index)
    {
        if(statements[index] is not LocalDeclarationStatement { Local: var local } || !RefStructs.Is(local.Type)
            || OwnedTypes.DisciplineOf(local.Type) == SubstructuralDiscipline.None)
        {
            return null;
        }

        return statements.Skip(index + 1).Any(statement => Suspends(statement) || CompletesAtExit(statement))
            ? "C# cannot keep a ref struct across an await, and its scope reaches one; end its scope before the await by enclosing the local in a block"
            : null;
    }

    private static bool Suspends(Statement statement)
    {
        var pending = new Stack<object>(BodyWalker.ChildrenOf(statement));
        while(pending.TryPop(out var node))
        {
            if((node is InvocationExpression { Method: { } method } && TaskResult.IsDrop(method)) || (node is Statement nested && CompletesAtExit(nested))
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