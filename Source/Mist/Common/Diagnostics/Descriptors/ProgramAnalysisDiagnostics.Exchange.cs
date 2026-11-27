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
}