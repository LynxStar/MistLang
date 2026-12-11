using Mist.Generated;
using Mist.ProgramModel.Model.Statements;
using Storm.Runtime;

namespace Mist.ProgramAnalysis.Flow;

internal sealed partial class FlowGraphBuilder
{
    // Type arguments are proven where the syntax is written, before its operands can add facts.
    private void RecordSite(SyntaxNode? syntax, FlowBlock current)
    {
        if(syntax is not null)
        {
            _ = syntaxSites.TryAdd(syntax, new FlowSite(current, current.Steps.Count));
        }
    }

    private void RecordSignature(LocalFunctionStatement function, FlowBlock current)
    {
        if(function.Function.DeclarationNode is not LocalFunctionDeclarationNode declaration)
        {
            return;
        }

        RecordSite(declaration.ReturnType, current);
        RecordSite(declaration.Parameters, current);

        foreach(var constraint in declaration.Constraints)
        {
            RecordSite(constraint, current);
        }
    }
}