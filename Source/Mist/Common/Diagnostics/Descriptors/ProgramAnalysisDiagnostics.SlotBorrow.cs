#pragma warning disable IDE0130
namespace Mist.Common.Diagnostics;
#pragma warning restore IDE0130

public static partial class ProgramAnalysisDiagnostics
{
    public static readonly MistDiagnostic OperandChangedInCall = new(
        DiagnosticNumber.Mint("MIST0579"),
        Title: "Call operand changed during the call",
        Template: "Cannot {action} '{place}' while the arguments of '{callee}' are evaluated: '{operand}' is already passed to it and could be ended or replaced. Compute it before the call.",
        Description: "A call evaluates its receiver and then its arguments from left to right, and holds each one from the moment it is evaluated until the call runs. Moving, writing or replacing what an earlier operand names, or borrowing a holder that could replace it, while a later argument is evaluated would hand the call a value that has already ended or been swapped out. Compute the later argument into a local before the call.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("action", SlotKind.Enum), new Slot("place", SlotKind.Name), new Slot("callee", SlotKind.Name), new Slot("operand", SlotKind.Name)]);
}