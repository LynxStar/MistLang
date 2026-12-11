using Mist.Generated;
using Mist.ProgramModel.Model.Statements;
using Storm.Runtime;

namespace Mist.ProgramAnalysis.Flow;

internal sealed partial class FlowGraphBuilder
{
    private FlowBlock StatementList(Block block, FlowBlock current)
    {
        var hasHoistedSignature = block.Statements.Any(statement => statement is LocalFunctionStatement);
        FlowSite? preceding = null;
        foreach(var statement in block.Statements)
        {
            var start = current;
            var before = start.Steps.Count;
            current = Statement(statement, current, preceding);
            if(hasHoistedSignature && !ReferenceEquals(start, current))
            {
                // A hoisted signature after a terminator uses the last reachable point in its own statement list.
                preceding = new FlowSite(start, before, preceding);
            }
        }

        return current;
    }

    // Type arguments are proven where the syntax is written, before its operands can add facts.
    private void RecordSite(SyntaxNode? syntax, FlowBlock current)
    {
        if(syntax is not null)
        {
            _ = syntaxSites.TryAdd(syntax, new FlowSite(current, current.Steps.Count));
        }
    }

    private void RecordSignature(LocalFunctionStatement function, FlowBlock current, FlowSite? preceding)
    {
        if(function.Function.DeclarationNode is not LocalFunctionDeclarationNode declaration)
        {
            return;
        }

        var signature = new FlowSite(current, current.Steps.Count, preceding);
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