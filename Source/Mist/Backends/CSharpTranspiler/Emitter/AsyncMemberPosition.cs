using Mist.Common.Diagnostics;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class AsyncMemberPosition
{
    public static void Refuse(SyntaxNode node, string position, DiagnosticBag diagnostics)
    {
        diagnostics.ReportAtNodeTyped(BackendDiagnostics.AsyncMemberPosition, node, null, new EnumValue(position));
    }
}