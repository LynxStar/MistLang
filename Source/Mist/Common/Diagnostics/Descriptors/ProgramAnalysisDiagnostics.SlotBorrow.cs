#pragma warning disable IDE0130
namespace Mist.Common.Diagnostics;
#pragma warning restore IDE0130

public static partial class ProgramAnalysisDiagnostics
{
    public static readonly MistDiagnostic NotAnOwningSlot = new(
        DiagnosticNumber.Mint("MIST0576"),
        Title: "Not an owning slot",
        Template: "Cannot {operation} '{location}': {reason}. Only an owning slot can: an owned local or parameter, a 'borrowed ref' parameter, or a field reached through 'this' or an owned, 'borrowed' or 'borrowed ref' binding.",
        Description: "A 'borrowed ref' parameter lends the caller's storage location, so the callee may leave a different value in it. Only a location that owns its contents can be lent that way: the location of a 'borrowed', 'frozen' or 'readonly ref' binding holds a lease of someone else's value, and a static field, an array element, a field of an ordinary type, a property or a call's result owns nothing. Lend a field of a 'borrowed' or 'borrowed ref' binding instead, or move the value into an owned local and lend that.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("operation", SlotKind.Enum), new Slot("location", SlotKind.Name), new Slot("reason", SlotKind.Enum)]);

    public static readonly MistDiagnostic SlotBorrowTypeDiffers = new(
        DiagnosticNumber.Mint("MIST0577"),
        Title: "Slot borrow location type differs",
        Template: "Cannot lend '{location}', declared '{locationType}', to 'borrowed ref' parameter '{parameter}' of type '{parameterType}': a slot borrow lends the location itself, so its declared type must be exactly the parameter's.",
        Description: "The callee of a 'borrowed ref' parameter may leave any value of the parameter's type in the caller's location, so the location must be declared with exactly that type: a wider location would let the caller read a value it never checked, and a narrower one would receive a value it cannot hold. Declare the location with the parameter's type, or lend a local of that type and assign the result back.",
        Category: DiagnosticCategory.Typ,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("location", SlotKind.Name), new Slot("locationType", SlotKind.Type), new Slot("parameter", SlotKind.Name), new Slot("parameterType", SlotKind.Type)]);

    public static readonly MistDiagnostic SlotBorrowWithoutRef = new(
        DiagnosticNumber.Mint("MIST0578"),
        Title: "Slot borrow written without ref",
        Template: "Write 'ref' before the argument for 'borrowed ref' parameter '{parameter}': the call lends the caller's storage location, and the call site must say so, as in 'ref {argument}'.",
        Description: "A 'borrowed ref' parameter lends the location, not the object, so the callee may leave a different value in it and the caller forgets what it knew about it. The call site writes 'ref' before such an argument so that a reader sees the location can change.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("parameter", SlotKind.Name), new Slot("argument", SlotKind.Name)]);

    public static readonly MistDiagnostic RefArgumentWithoutRef = new(
        DiagnosticNumber.Mint("MIST0696"),
        Title: "Ref argument written without ref",
        Template: "Write 'ref' before the argument for 'ref' parameter '{parameter}': the callee may write the caller's storage location, and the call site must say so, as in 'ref {argument}'.",
        Description: "A 'ref' parameter aliases the caller's storage location, so an assignment to it inside the callee changes the caller's variable. The call site writes 'ref' before such an argument so that a reader sees which variables a call can change. A .NET 'ref' or 'out' parameter is a 'ref' parameter and takes the same keyword.",
        Category: DiagnosticCategory.Typ,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("parameter", SlotKind.Name), new Slot("argument", SlotKind.Name)],
        Related: [DiagnosticNumber.Mint("MIST0578")]);

    public static readonly MistDiagnostic ReceiverReplaced = new(
        DiagnosticNumber.Mint("MIST0580"),
        Title: "Owned struct receiver replaced",
        Template: "Cannot {action} 'this' in '{member}': a member changes its owned struct receiver in place. Change its fields instead, or write a static member that takes the struct as a 'borrowed ref' parameter and leaves another value there.",
        Description: "In a member of an owned struct, 'this' is the receiver's storage location, and the caller still owns the value in it. Assigning 'this' as a whole would end that value without its owner and leave a new one the caller never made. Change the fields instead, or write a static member that takes the value as 'borrowed ref' and leaves a different value in the caller's location.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("action", SlotKind.Enum), new Slot("member", SlotKind.Name)]);
}