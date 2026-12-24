#pragma warning disable IDE0130
namespace Mist.Common.Diagnostics;
#pragma warning restore IDE0130

public static partial class ProgramAnalysisDiagnostics
{
    public static readonly MistDiagnostic PackedStructTooWide = new(
        DiagnosticNumber.Mint("MIST0725"),
        Title: "Packed struct does not fit its number",
        Template: "Packed struct '{type}' needs {needed} bits and '{storage}' holds {held}. Field '{field}' is the first that does not fit.",
        Description: "The fields of a packed struct share one number, each taking the bits its type states, from the lowest bit up. Together they need more bits than the number type has. Name a wider number type, or narrow a field's type.",
        Category: DiagnosticCategory.Dec,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("type", SlotKind.Name), new Slot("needed", SlotKind.Name), new Slot("storage", SlotKind.Name), new Slot("held", SlotKind.Name), new Slot("field", SlotKind.Name)]);

    public static readonly MistDiagnostic PackedFieldHasNoWidth = new(
        DiagnosticNumber.Mint("MIST0726"),
        Title: "Packed field has no fixed width",
        Template: "Field '{field}' of packed struct '{type}' has type '{fieldType}', which has no fixed number of bits: {reason}.",
        Description: "Every field of a packed struct takes a fixed number of bits of the struct's number. Use bool, a whole number type, a refinement of one, an enum whose members are whole numbers, or another packed struct; hold anything else in an ordinary struct beside the packed one.",
        Category: DiagnosticCategory.Dec,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("field", SlotKind.Name), new Slot("type", SlotKind.Name), new Slot("fieldType", SlotKind.Name), new Slot("reason", SlotKind.Name)]);

    public static readonly MistDiagnostic PackedStorageNotANumber = new(
        DiagnosticNumber.Mint("MIST0727"),
        Title: "Packed struct needs a whole number type",
        Template: "Packed struct '{type}' names '{storage}', which is not a whole number type. Name one of byte, sbyte, ushort, short, uint, int, ulong or long.",
        Description: "A packed struct is stored in one whole number, and converts to and from it.",
        Category: DiagnosticCategory.Dec,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("type", SlotKind.Name), new Slot("storage", SlotKind.Name)]);

    public static readonly MistDiagnostic PackedMemberNotBuilt = new(
        DiagnosticNumber.Mint("MIST0728"),
        Title: "Packed struct member not built in the exploration",
        Template: "Packed struct '{type}': {what} is not built in the exploration.",
        Description: "The exploration of packed structs (MIST-4211) refuses what it does not lower, so that nothing reaches the C# compiler.",
        Category: DiagnosticCategory.Dec,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("type", SlotKind.Name), new Slot("what", SlotKind.Name)]);
}
