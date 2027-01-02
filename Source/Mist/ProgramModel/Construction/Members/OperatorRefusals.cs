using Mist.Common.Diagnostics;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramModel.Construction.Members;

internal static class OperatorRefusals
{
    public static void Report(OperatorRefusal refusal, SyntaxNode node, DiagnosticBag diagnostics)
    {
        diagnostics.ReportAtNodeTyped(Descriptor(refusal), node, null);
    }

    private static MistDiagnostic Descriptor(OperatorRefusal refusal)
    {
        return refusal switch
        {
            OperatorRefusal.NotStatic => ProgramModelDiagnostics.OperatorMustBeStatic,
            OperatorRefusal.Async => ProgramModelDiagnostics.AsyncOnlyOnMethods,
            OperatorRefusal.SourceMissing => ProgramModelDiagnostics.CastOperatorMissingParameter,
            OperatorRefusal.ExtraParameters => ProgramModelDiagnostics.CastOperatorTooManyParameters,
            _ => throw new ArgumentOutOfRangeException(nameof(refusal), refusal, null),
        };
    }
}