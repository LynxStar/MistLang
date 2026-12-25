#pragma warning disable IDE0130
namespace Mist.Common.Diagnostics;
#pragma warning restore IDE0130

public static partial class ProgramAnalysisDiagnostics
{
    public static readonly MistDiagnostic ExchangeOperandNotALocation = new(
        DiagnosticNumber.Mint("MIST0516"),
        Title: "Exchange operand not a location",
        Template: "Cannot {action} {operand}: each operand of '{operator}' must be a storage location named in this scope, a local, a parameter, a field path or an array element.",
        Description: "An exchange operator reads and writes its operands in place, so each must be storage the current scope names: a local or a parameter, a field reached from one of them, from 'this' or from a type, or an array element. A property or an indexer runs code rather than naming storage, and a call result is no storage at all. A packed field shares its bytes with its neighbours, so it is not a location of its own; the whole packed struct is. Exchange the field behind the property, or read the value into a local first.",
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

    public static readonly MistDiagnostic TakeIntoItsSource = new(
        DiagnosticNumber.Mint("MIST0613"),
        Title: "Take into part of its source",
        Template: "Cannot take '{source}' into '{receiver}': '{receiver}' is reached through '{source}', which holds its default by the time the take stores.",
        Description: "A take reads its source, leaves the source holding its type's default, and then stores the value in the receiving location. When the receiving location is reached through the source, that store would go through the default the take just left, or would make the value hold itself. Store the value in a location that is not part of it.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("source", SlotKind.Name), new Slot("receiver", SlotKind.Name)],
        Related: [DiagnosticNumber.Mint("MIST0583")]);

    public static readonly MistDiagnostic UntestableElementQualification = new(
        DiagnosticNumber.Mint("MIST0683"),
        Title: "Runtime test cannot establish element qualification",
        Template: "Testing '{source}' against '{target}' requires proof of the element lease at compile time.",
        Description: "Array element ownership is erased at runtime. A type test can only use a qualification already known for the input.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("source", SlotKind.Type), new Slot("target", SlotKind.Type)]);

    public static readonly MistDiagnostic RetainedArrayLease = new(
        DiagnosticNumber.Mint("MIST0681"),
        Title: "Lease cannot be retained here",
        Template: "Cannot retain or transfer this lease: {reason}.",
        Description: "A retained lease stays within the lifetime of its lender and ends with its holder. A guarded store must establish that the destination is empty.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("reason", SlotKind.Text)]);

    public static readonly MistDiagnostic OwnedArrayElementAccess = new(
        DiagnosticNumber.Mint("MIST0680"),
        Title: "Owned array element requires accountable access",
        Template: "The array '{array}' owns its elements. Use ':=:' to rearrange them or '=:' to take responsibility for the displaced value.",
        Description: "An exchange preserves both values. Reading, lending, enumerating or overwriting an owned element independently can duplicate its owner or lose its cleanup obligation.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("array", SlotKind.Type)]);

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
}