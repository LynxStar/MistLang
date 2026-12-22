#pragma warning disable IDE0130
namespace Mist.Common.Diagnostics;
#pragma warning restore IDE0130

public static partial class ProgramAnalysisDiagnostics
{
    public static readonly MistDiagnostic RefOnValueParameter = new(
        DiagnosticNumber.Mint("MIST0697"),
        Title: "Ref argument for a value parameter",
        Template: "This argument is written 'ref', but {parameter} is not declared 'ref', so it does not accept a 'ref' argument. Remove the 'ref'.",
        Description: "Writing 'ref' before an argument says the callee may write the caller's variable, but the parameter it fills takes a value, so nothing the callee does would reach that variable. Remove 'ref' from the argument, or declare the parameter 'ref' if the callee should write the caller's variable.",
        Category: DiagnosticCategory.Typ,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("parameter", SlotKind.Symbol)]);
}