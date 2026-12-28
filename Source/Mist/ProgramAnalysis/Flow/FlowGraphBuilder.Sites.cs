using Mist.Generated;
using Mist.ProgramModel.Model.Statements;
using Storm.Runtime;

namespace Mist.ProgramAnalysis.Flow;

internal sealed partial class FlowGraphBuilder
{
    private readonly List<(FlowSite From, FlowBlock To)> checkingEntries = [];

    private FlowBlock StatementList(Block block, FlowBlock current)
    {
        for(var i = 0; i < block.Statements.Count; i++)
        {
            var start = current;
            var before = start.Steps.Count;
            current = Statement(block.Statements[i], current);
            if(i + 1 < block.Statements.Count && !ReferenceEquals(start, current))
            {
                checkingEntries.Add((new FlowSite(start, before), current));
            }
        }

        return current;
    }

    private FlowBlock Untaken(FlowBlock current)
    {
        var next = NewBlock();
        checkingEntries.Add((new FlowSite(current, current.Steps.Count), next));
        return next;
    }

    private void RecordSite(SyntaxNode? syntax, FlowBlock current)
    {
        if(syntax is not null)
        {
            _ = syntaxSites.TryAdd(syntax, new FlowSite(current, current.Steps.Count));
        }
    }

    private void RecordLocalFunction(LocalFunctionStatement function, FlowBlock current)
    {
        var signature = new FlowSite(current, current.Steps.Count);
        _ = localFunctionSites.TryAdd(function, signature);
        if(function.Function.DeclarationNode is not LocalFunctionDeclarationNode declaration)
        {
            return;
        }

        recordSite(declaration.ReturnType);
        recordSite(declaration.Parameters);

        foreach(var constraint in declaration.Constraints)
        {
            recordSite(constraint);
        }

        void recordSite(SyntaxNode? syntax)
        {
            if(syntax is not null)
            {
                _ = syntaxSites.TryAdd(syntax, signature);
            }
        }
    }
}