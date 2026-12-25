#pragma warning disable IDE0130
namespace Mist.Common.Diagnostics;
#pragma warning restore IDE0130

public static partial class ProgramAnalysisDiagnostics
{
    public static readonly MistDiagnostic CloneReturnNotFresh = new(
        DiagnosticNumber.Mint("MIST0543"),
        Title: "Clone result not fresh",
        Template: "'{member}' of '{type}' must return a value it creates, and this one is not: {reason}. A fresh value is a construction, 'default', an array or collection literal, a verified 'Clone()' result, or a call to a member whose every return is fresh.",
        Description: "The 'Clone()' of a type that is not owned promises its caller a new object nothing else holds, so a caller may change the copy without touching the original. Every return in its body must therefore be a value the body creates. Return the construction itself rather than a local that holds it; or declare the type 'owned' so that its 'Clone()' returns 'owned T'.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("member", SlotKind.Name), new Slot("type", SlotKind.Type), new Slot("reason", SlotKind.Name)],
        Related: [DiagnosticNumber.Mint("MIST0263")]);

    public static readonly MistDiagnostic CloneSlotReceiverLevel = new(
        DiagnosticNumber.Mint("MIST0544"),
        Title: "Clone filler requires stronger access",
        Template: "'{type}' does not fill slot '{slot}' of '{abstractType}': its '{member}' requires {required} access to 'this', and the slot guarantees {available} access.",
        Description: "A caller can clone through a readonly ref lease on a type parameter. The member filling 'IClonable<T>.Clone()' must be callable at the receiver level declared by the slot.",
        Category: DiagnosticCategory.Dec,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("type", SlotKind.Type), new Slot("slot", SlotKind.Name), new Slot("abstractType", SlotKind.Type), new Slot("member", SlotKind.Name),
            new Slot("required", SlotKind.Enum), new Slot("available", SlotKind.Enum)],
        Related: [DiagnosticNumber.Mint("MIST0186")]);
}