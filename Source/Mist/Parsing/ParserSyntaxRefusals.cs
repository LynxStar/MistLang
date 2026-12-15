using Mist.Common.Diagnostics;
using Mist.Generated;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.Parsing;

internal static class ParserSyntaxRefusals
{
    public static void Check(SyntaxNode node, DiagnosticBag diagnostics)
    {
        switch(node)
        {
            case BareKeywordFunctionTypeResultlessFunctionTypeNode or EmptyKeywordFunctionTypeResultlessFunctionTypeNode:
                diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.FunctionTypeNeedsAResult, node, null);
                break;
            case LambdaParamListNode parameters:
                var typed = parameters.LambdaParam is TypedLambdaParamLambdaParamNode;
                if(parameters.LambdaParams.Any(parameter => (parameter is TypedLambdaParamLambdaParamNode) != typed))
                {
                    diagnostics.ReportAtNodeTyped(ParserDiagnostics.MixedLambdaParameterTyping, node, null);
                }

                break;
        }
    }
}