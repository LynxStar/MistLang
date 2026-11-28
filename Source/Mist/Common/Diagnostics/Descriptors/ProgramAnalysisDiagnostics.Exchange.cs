#pragma warning disable IDE0130
namespace Mist.Common.Diagnostics;
#pragma warning restore IDE0130

public static partial class ProgramAnalysisDiagnostics
{
    public static readonly MistDiagnostic ExchangeOperandNotALocation = new(
        DiagnosticNumber.Mint("MIST0516"),
        Title: "Exchange operand not a location",
        Template: "Cannot {action} {operand}: each operand of '{operator}' must be a storage location named in this scope, a local, a parameter, a field path or an array element.",
        Description: "An exchange operator reads and writes its operands in place, so each must be storage the current scope names: a local or a parameter, a field reached from one of them, from 'this' or from a type, or an array element. A property or an indexer runs code rather than naming storage, and a call result is no storage at all. Exchange the field behind the property, or read the value into a local first.",
        Category: DiagnosticCategory.Typ,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("action", SlotKind.Enum), new Slot("operand", SlotKind.Name), new Slot("operator", SlotKind.Enum)],
        Related: [DiagnosticNumber.Mint("MIST0209")]);

    public static readonly MistDiagnostic SwapTypesDiffer = new(
        DiagnosticNumber.Mint("MIST0517"),
        Title: "Swapped operands differ in type",
        Template: "Cannot swap a '{left}' with a '{right}': both operands of ':=:' must have exactly the same type, since each receives the other's value.",
        Description: "A swap stores each operand's value in the other, so a conversion in either direction would leave one side holding a value of a type it was not declared with. Swap two locations of the same type, or convert through a local and assign.",
        Category: DiagnosticCategory.Typ,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("left", SlotKind.Type), new Slot("right", SlotKind.Type)]);

    public static readonly MistDiagnostic TakeSourceNotDefaultable = new(
        DiagnosticNumber.Mint("MIST0518"),
        Title: "Take source has no default",
        Template: "Cannot take from this '{type}': ':=' leaves the source holding its type's default, and '{type}' has none. Make the source optional, or put a value in its place with '=:'.",
        Description: "A take moves the source's value out and fills the source with the default of its type, so the type must have one. An optional type always does, since it fills with void. Declare the source optional, or replace its value with one you supply.",
        Category: DiagnosticCategory.Typ,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("type", SlotKind.Type)],
        Related: [DiagnosticNumber.Mint("MIST0180")]);

    public static readonly MistDiagnostic TakeFromItself = new(
        DiagnosticNumber.Mint("MIST0519"),
        Title: "Take from itself",
        Template: "Cannot take {operand} into itself: the two sides of ':=' must be distinct locations.",
        Description: "A take moves a value from one location into another and leaves the default behind, so a take whose two sides name the same location moves nothing. Name two different locations.",
        Category: DiagnosticCategory.Typ,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("operand", SlotKind.Name)]);

    public static readonly MistDiagnostic TakeDeclarationTypeDiffers = new(
        DiagnosticNumber.Mint("MIST0520"),
        Title: "Take declaration type differs",
        Template: "Cannot declare '{name}' as '{declared}' with ':=': a local declared by a take has exactly its source's type, '{source}'. Declare it as '{source}', or with 'var'.",
        Description: "A take into a new local moves the source's value into it unchanged, so the local is declared with exactly the source's type. Write that type, or 'var' to infer it.",
        Category: DiagnosticCategory.Typ,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("name", SlotKind.Name), new Slot("declared", SlotKind.Type), new Slot("source", SlotKind.Type)]);

    public static readonly MistDiagnostic ExchangeOperandHoldsTheOther = new(
        DiagnosticNumber.Mint("MIST0583"),
        Title: "Exchange operand holds the other",
        Template: "Cannot {action} '{first}' and '{second}': for an owned value neither operand may hold the other, or an object would own itself.",
        Description: "An exchange of an owned value moves each operand's value into the other location. When one location is the other, or is reached through the value the other holds, the exchange would leave an object holding itself, or holding the location it was moved out of. Exchange two distinct locations that do not reach one another, or take the inner value into a local first.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("action", SlotKind.Enum), new Slot("first", SlotKind.Name), new Slot("second", SlotKind.Name)]);

    public static readonly MistDiagnostic MoveOutOfOwningSlot = new(
        DiagnosticNumber.Mint("MIST0584"),
        Title: "Move out of an owning slot",
        Template: "Cannot {action} '{location}': a field or a 'borrowed ref' parameter is never left empty. {remedy}",
        Description: "An owned value leaves a field, or the location a 'borrowed ref' parameter lends, only by an exchange, which puts another value in its place in the same expression. A plain move would leave the location empty while its holder still names it. Where the location can be written, take the value with ':=', which leaves the type's default behind (an optional type has one), or replace it with '=:'; where the type has a 'Clone()', pass a copy. A readonly location is never exchanged, so its value can only be copied. A type's own 'Drop()' consumes the whole object, so it may consume its fields.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("action", SlotKind.Enum), new Slot("location", SlotKind.Name), new Slot("remedy", SlotKind.Text)],
        Related: [DiagnosticNumber.Mint("MIST0227")]);

    public static readonly MistDiagnostic EndingUnsupported = new(
        DiagnosticNumber.Mint("MIST0586"),
        Title: "Ending unsupported by backend",
        Template: "Cannot end the old value of '{subject}' here: {reason}. This is a limit of the C# backend, not a rule of Mist.",
        Description: "A value an operator or an assignment ends is released where it ends, once. The C# backend cannot yet release it in five places: an unused replace result used inside a for-loop iterator, which has no statement of its own to end it at; a store into a struct or type-parameter field or automatic property its constructor reaches on one path with it stored and on another without, since the constructor cannot tell whether it yet holds a value; a store of the whole struct, 'this = ...', that its constructor reaches after storing such a field or property on some paths only, for the same reason; an assignment to an automatic property that is not a statement of its own, since a property cannot be lent by reference; and a store into the backing field of a struct-typed property from its own setter, which cannot tell its first store from an overwrite. Assign the replaced value to a local first, store the field or property exactly once on every path (before a whole 'this = ...' store, on every path or on none), make the property's assignment a statement, or make the property automatic.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("subject", SlotKind.Name), new Slot("reason", SlotKind.Enum)]);

    public static readonly MistDiagnostic StaleTarget = new(
        DiagnosticNumber.Mint("MIST0587"),
        Title: "Assignment target goes stale",
        Template: "'{target}' is reached through '{read}', which {writer} replaces before the store. Split the statement.",
        Description: "An assignment finds the location it stores into before it evaluates the value it stores. When that value replaces an owned value the location is reached through, the old value has ended by the time of the store, and the new value would go into an object nothing holds any more. Evaluate the value into a local first, then store it.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("target", SlotKind.Name), new Slot("read", SlotKind.Name), new Slot("writer", SlotKind.Enum)],
        Related: [DiagnosticNumber.Mint("MIST0583")]);
}