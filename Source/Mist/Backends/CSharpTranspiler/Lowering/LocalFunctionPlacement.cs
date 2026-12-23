using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Where a block's local functions are written. Mist scopes one to its whole statement list (local-functions 3.1), but a
/// release puts the rest of the list in a <c>try</c>, and C# scopes a function written there to that <c>try</c>. So the
/// ones the statements before it reach go ahead of the <c>try</c>, and a function that calls a later one is written
/// beside it, after the locals the later one captures.
/// </summary>
internal static class LocalFunctionPlacement
{
    public static IReadOnlyList<Statement> Ordered(IReadOnlyList<Statement> statements)
    {
        var positions = Positions(statements);
        if(positions.Count < 2)
        {
            return statements;
        }

        return [.. statements.Select((statement, index) => (Statement: statement, At: statement is LocalFunctionStatement
                ? Reached([statement], statements, positions).Append(index).Max() : index))
            .OrderBy(entry => entry.At)
            .Select(entry => entry.Statement)];
    }

    public static IReadOnlyList<LocalFunctionStatement> NeededThrough(IReadOnlyList<Statement> statements, int last)
    {
        var positions = Positions(statements);
        return positions.Values.All(at => at <= last)
            ? []
            : [.. Reached(statements.Take(last + 1), statements, positions).Where(at => at > last).Order().Select(at => (LocalFunctionStatement)statements[at])];
    }

    private static Dictionary<Method, int> Positions(IReadOnlyList<Statement> statements)
    {
        var positions = new Dictionary<Method, int>(ReferenceEqualityComparer.Instance);
        for(var i = 0; i < statements.Count; i++)
        {
            if(statements[i] is LocalFunctionStatement declared)
            {
                positions[declared.Function] = i;
            }
        }

        return positions;
    }

    private static HashSet<int> Reached(IEnumerable<Statement> from, IReadOnlyList<Statement> statements, Dictionary<Method, int> positions)
    {
        var reached = new HashSet<int>();
        var pending = new Stack<Statement>(from);
        while(pending.TryPop(out var statement))
        {
            foreach(var entered in BodyWalker.DescendantsAndSelf(statement).Select(LocalFunctionReads.Entered).OfType<Method>())
            {
                if(positions.TryGetValue(entered.SourceDeclaration ?? entered, out var at) && reached.Add(at))
                {
                    pending.Push(statements[at]);
                }
            }
        }

        return reached;
    }
}