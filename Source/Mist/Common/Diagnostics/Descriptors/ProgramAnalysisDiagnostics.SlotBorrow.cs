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

    public static readonly MistDiagnostic OperandChangedInCall = new(
        DiagnosticNumber.Mint("MIST0579"),
        Title: "Call operand changed during the call",
        Template: "Cannot {action} '{place}' while the arguments of '{callee}' are evaluated: '{operand}' is already passed to it and could be ended or replaced. Compute it before the call.",
        Description: "A call evaluates its receiver and then its arguments from left to right, and holds each one from the moment it is evaluated until the call runs. Moving, writing or replacing what an earlier operand names, or borrowing a holder that could replace it, while a later argument is evaluated would hand the call a value that has already ended or been swapped out. Compute the later argument into a local before the call.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("action", SlotKind.Enum), new Slot("place", SlotKind.Name), new Slot("callee", SlotKind.Name), new Slot("operand", SlotKind.Name)]);

    public static readonly MistDiagnostic ReceiverReplaced = new(
        DiagnosticNumber.Mint("MIST0580"),
        Title: "Owned struct receiver replaced",
        Template: "Cannot {action} 'this' in '{member}': a member changes its owned struct receiver in place. Change its fields instead, or write a static member that takes the struct as a 'borrowed ref' parameter and leaves another value there.",
        Description: "In a member of an owned struct, 'this' is the receiver's storage location, and the caller still owns the value in it. Assigning 'this' as a whole would end that value without its owner and leave a new one the caller never made. Change the fields instead, or write a static member that takes the value as 'borrowed ref' and leaves a different value in the caller's location.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("action", SlotKind.Enum), new Slot("member", SlotKind.Name)]);

    public static readonly MistDiagnostic LentLocationInAsync = new(
        DiagnosticNumber.Mint("MIST0581"),
        Title: "Location lent in async code",
        Template: "Cannot lend '{subject}' by location here: {reason}. The C# backend cannot hold a storage location across an await.",
        Description: "A lease local of a 'linear' or 'affine' struct, a fresh value lent by location to a synchronous member, and the 'this' of a struct each hold a storage location rather than a copy of the value, and the C# backend cannot keep a location alive across an await. An async member instead carries an owned value it takes by 'ref' or by location, and an owned struct receiver it changes, in a cell written back to the caller's location before its task completes. So async code cannot hold such a lease local; a value made for such a lend cannot be held while a later argument awaits; an async local function cannot take a struct's 'this'; an async member cannot take by reference a value that is not an owned value, nor change the receiver of a copyable struct, since nothing keeps the caller's value lent while its task runs; and an async member that holds its receiver in a cell cannot fill a slot or be used as a value. A 'linear' or 'affine' ref struct local is released at the end of its scope, so in async code its scope cannot reach an await, nor can async code take a ref struct parameter. A location lent to a cell stays lent until the call's task completes, and the backend writes the cell back through a delegate, so a call whose task is held past it cannot lend a 'ref' parameter or local, a location passed by location, or the 'this' of a struct that is not itself in a cell. Make the code synchronous, await the call where it is made, compute the awaiting argument before the call, pass the value 'owned' and hand it back, or enclose a ref struct local in a block that ends before the await.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("subject", SlotKind.Name), new Slot("reason", SlotKind.Enum)]);

    public static readonly MistDiagnostic LentLocationUnsupported = new(
        DiagnosticNumber.Mint("MIST0582"),
        Title: "Location lend unsupported by backend",
        Template: "Cannot lend '{subject}' by location: {reason}. This is a limit of the C# backend, not a rule of Mist.",
        Description: "A 'borrowed' parameter of a 'linear' or 'affine' struct is lent as the caller's storage location, because a copy would be a second holder of a single-holder value. The C# backend passes such a value by 'ref', so it cannot lend what C# cannot take a reference to, or declare such a parameter where C# allows no 'ref'. A 'with' scope installs such a value by location too, as it does any struct that is an owned value and not copyable, and the backend can install only a value made for the scope or a context binding it already holds, no ref struct as a context value, and cannot read in place a context value of a type parameter that is not constrained to a class. Lend a local or a field, or a value made for the call, declare the parameter on a method, and install a value made for its 'with'.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("subject", SlotKind.Name), new Slot("reason", SlotKind.Enum)]);
}