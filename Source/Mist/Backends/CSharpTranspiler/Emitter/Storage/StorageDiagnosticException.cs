using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.Backends.CSharpTranspiler.Emitter.Storage;

public sealed class StorageDiagnosticException(MistDiagnostic descriptor, SyntaxNode? node, ImmutableArray<SlotValue> arguments)
    : Exception(descriptor.Title)
{
    public void Report(DiagnosticBag diagnostics)
    {
        if(node is null)
        {
            diagnostics.ReportTyped(descriptor, new Absent(AbsenceReason.Unavailable), arguments.AsSpan());
        }
        else
        {
            diagnostics.ReportAtNodeTyped(descriptor, node, null, arguments.AsSpan());
        }
    }
}