#pragma warning disable IDE0130
namespace Mist.Common.Diagnostics;
#pragma warning restore IDE0130

public static partial class ProgramAnalysisDiagnostics
{
    public static readonly MistDiagnostic CloneReturnNotFresh = new(
        DiagnosticNumber.Mint("MIST0543"),
        Title: "Clone result not fresh",
        Template: "'{member}' of '{type}' must return a value it creates, and this one is not: {reason}. A fresh value is a construction, 'default', an array or collection literal, a verified 'Clone()' result, a call to a member whose every return is fresh, or a local holding only such values that nothing else was given.",
        Description: "The 'Clone()' of a type that is not owned promises its caller a new object nothing else holds, so a caller may change the copy without touching the original. Every return in its body must therefore be a value the body creates. Return a construction, or a local built from one that the body gives to nothing else; or declare the type 'owned' so that its 'Clone()' returns 'owned T'.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("member", SlotKind.Name), new Slot("type", SlotKind.Type), new Slot("reason", SlotKind.Name)],
        Related: [DiagnosticNumber.Mint("MIST0263")]);

    public static readonly MistDiagnostic CloneSlotConsumesReceiver = new(
        DiagnosticNumber.Mint("MIST0544"),
        Title: "Slot filler consumes its receiver",
        Template: "'{type}' does not fill slot '{slot}' of '{abstractType}': its '{member}' takes 'this' owned, and a call through the slot leaves its receiver with the caller.",
        Description: "Generic code calls an abstract slot on a value of a type parameter it may hold only as a lease, and after the call the receiver stays with the caller, so the member of an owned type that fills the slot may lend 'this' but never consume it. A filler that takes 'this' owned, by its clause or by what its body does with 'this', would end a value its caller still holds; for 'IClonable<T>.Clone()' it would hand the caller the very object it keeps. Give the member no 'this' tier, or a lending one, and leave 'this' with the caller.",
        Category: DiagnosticCategory.Dec,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("type", SlotKind.Type), new Slot("slot", SlotKind.Name), new Slot("abstractType", SlotKind.Type), new Slot("member", SlotKind.Name)],
        Related: [DiagnosticNumber.Mint("MIST0186")]);
}