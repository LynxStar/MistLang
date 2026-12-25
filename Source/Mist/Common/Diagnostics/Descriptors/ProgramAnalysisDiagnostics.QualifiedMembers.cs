#pragma warning disable IDE0130
namespace Mist.Common.Diagnostics;
#pragma warning restore IDE0130

public static partial class ProgramAnalysisDiagnostics
{
    public static readonly MistDiagnostic QualifiedClosingNotConformed = new(
        DiagnosticNumber.Mint("MIST0634"),
        Title: "Qualified member's closing not conformed",
        Template: "'{type}' does not conform to '{closing}', so '{member}' cannot implement it. A qualified member implements a closing its class or struct lists in its base list or in one of its 'with' blocks.",
        Description: "A member whose name is qualified by a closing, such as 'int IA<1>.Size()', implements that closing's slot, which only a class or struct conforming to the closing has. The type lists neither that closing nor an abstract inheriting it, in its base list or in a 'with' block, or it is not a class or struct, or the qualifier names a type that is not an abstract. A closing reached only through a base class does not count. Add the closing to the type's base list, or name one the type conforms to.",
        Category: DiagnosticCategory.Dec,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("type", SlotKind.Type), new Slot("closing", SlotKind.Type), new Slot("member", SlotKind.Name)]);

    public static readonly MistDiagnostic QualifiedSlotNotFound = new(
        DiagnosticNumber.Mint("MIST0635"),
        Title: "Qualified member implements no slot",
        Template: "'{closing}' declares no instance slot that '{member}' implements: no {kind} of that name has its signature there.",
        Description: "A member qualified by a closing implements a slot the named abstract itself declares, with the same name, kind, parameter types, passing modes, type parameters and return type, read through the closing's arguments, and for a property no accessor the slot lacks. Here none matches. A slot inherited from another abstract is implemented by naming the abstract that declares it. Correct the signature, or qualify the member by the abstract that declares the slot.",
        Category: DiagnosticCategory.Dec,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("closing", SlotKind.Type), new Slot("member", SlotKind.Name), new Slot("kind", SlotKind.Enum)]);

    public static readonly MistDiagnostic SlotFilledTwice = new(
        DiagnosticNumber.Mint("MIST0637"),
        Title: "Slot filled twice at one closing",
        Template: "Slot '{slot}' of '{closing}' is filled twice in '{type}': by '{member}' and by {other}.",
        Description: "Two qualified members, or a qualified member and a 'with' block mapping, fill the same slot of the same closing, so the closing would have two answers for one call. Keep one of them.",
        Category: DiagnosticCategory.Dec,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("slot", SlotKind.Name), new Slot("closing", SlotKind.Type), new Slot("type", SlotKind.Type), new Slot("member", SlotKind.Name), new Slot("other", SlotKind.Text)]);

    public static readonly MistDiagnostic AmbiguousClosingCall = new(
        DiagnosticNumber.Mint("MIST0638"),
        Title: "Call ambiguous across closings",
        Template: "'{member}' on '{type}' is ambiguous: {closings} each answer it, and the call names none of them. Call it through a value held as one closing.",
        Description: "The type conforms to one abstract at more than one closing and has no member of its own that answers the name, so each closing answers the call with its own qualified member, 'with' mapping or default, and a call on the type does not say which. Hold the value as the closing whose answer is wanted, for example 'IA<1> one = value; one.Size()'.",
        Category: DiagnosticCategory.Nam,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("member", SlotKind.Name), new Slot("type", SlotKind.Type), new Slot("closings", SlotKind.Sequence, SlotKind.Type)]);
}