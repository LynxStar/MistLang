using Mist.ProgramModel;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis;

internal static partial class LentLocationDecision
{
    /// <summary>
    /// A <c>linear</c> or <c>affine</c> ref struct local declared at <paramref name="index"/> in async code, when its block
    /// later completes a task: the last statement before the first await that uses it, which its release follows, or the reason
    /// it cannot be released there. C# holds no ref struct across an await, and a release at the end of the scope would hold it
    /// across every await before that end. A task the block holds or discards completes at the block's end, and a held task
    /// awaits nothing where it is made. A block that declares something before that use keeps it in scope past the release, so
    /// the release stands in line, where a return or a break before it would skip it.
    /// </summary>
    public static (int End, string? Refusal)? AsyncRegion(IReadOnlyList<Statement> statements, int index)
    {
        if(statements[index] is not LocalDeclarationStatement { Local: var local } || !RefStructs.Is(local.Type)
            || OwnedTypes.DisciplineOf(local.Type) == SubstructuralDiscipline.None)
        {
            return null;
        }

        var suspending = statements.Count;
        var completes = false;
        for(var at = index + 1; at < statements.Count && suspending == statements.Count; at++)
        {
            if(Suspends(statements[at]))
            {
                suspending = at;
            }

            completes |= suspending == at || CompletesAtExit(statements[at]);
        }

        if(!completes)
        {
            return null;
        }

        for(var at = suspending + 1; at < statements.Count; at++)
        {
            if(Uses(statements[at], local))
            {
                return (at, "a 'linear' or 'affine' ref struct local is used after an await, so it cannot be released before it");
            }
        }

        if(suspending < statements.Count && Uses(statements[suspending], local))
        {
            return (suspending, "a 'linear' or 'affine' ref struct local is used in a statement that awaits, so it cannot be released before the await");
        }

        var end = index;
        for(var at = index + 1; at < suspending; at++)
        {
            if(Uses(statements[at], local))
            {
                end = at;
            }
        }

        return Declares(statements, index + 1, end) && statements.Skip(index + 1).Take(end - index).Any(statement => Leaves(statement, inLoop: false))
            ? (end, "a 'linear' or 'affine' ref struct local is released after its last use before an await, and a return or a break before that use, in a block that declares a value before it, would skip the release")
            : (end, null);
    }

    public static bool Declares(IReadOnlyList<Statement> statements, int from, int end)
    {
        return statements.Skip(from).Take(end - from + 1)
            .Any(statement => statement is LocalDeclarationStatement or TupleDeconstructionStatement or LocalFunctionStatement || CompletesAtExit(statement));
    }

    private static bool Uses(Statement statement, LocalVariable local)
    {
        return BodyWalker.DescendantsAndSelf(statement).OfType<LocalReferenceExpression>().Any(read => ReferenceEquals(read.Local, local));
    }

    private static bool Suspends(Statement statement)
    {
        var pending = new Stack<object>(BodyWalker.ChildrenOf(statement));
        while(pending.TryPop(out var node))
        {
            if((node is InvocationExpression { Method: { } method } && TaskResult.IsDrop(method)) || (node is Statement nested && CompletesAtExit(nested)))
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

    private static bool Leaves(object node, bool inLoop)
    {
        return node switch
        {
            ReturnStatement => true,
            BreakStatement => !inLoop,
            LambdaExpression or LocalFunctionStatement or AsyncBlockExpression => false,
            _ => BodyWalker.ChildrenOf(node).Any(child => Leaves(child, inLoop || node is WhileStatement or ForStatement or ForEachStatement)),
        };
    }
}