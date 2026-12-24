#pragma warning disable IDE0130
namespace Mist.Common.Diagnostics;
#pragma warning restore IDE0130

public static partial class ProgramModelDiagnostics
{
    public static readonly MistDiagnostic NotAPackedGroup = new(
        DiagnosticNumber.Mint("MIST0730"),
        Title: "Not a packed group",
        Template: "'{word}(...) {{ ... }}' is not a member. A group of fields that share storage is written 'packed(type) {{ ... }}', and a constructor names each of its parameters.",
        Description: "A member starts with a name, a type in parentheses and a brace. That is the shape of a packed group, whose first word is 'packed', as in 'packed(ushort) { public bool Ready; }'. A constructor has the same start, but each of its parameters has a name after its type. Write 'packed', or name the parameter.",
        Category: DiagnosticCategory.Dec,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("word", SlotKind.Name)]);

    public static readonly MistDiagnostic NotReservedBits = new(
        DiagnosticNumber.Mint("MIST0731"),
        Title: "Not reserved bits",
        Template: "'{word} {count};' is not a packed field. Bits that no field takes are written 'reserved {count};'.",
        Description: "An entry of a packed group is a field, with a type and a name, or a count of bits that no field takes, which is written with the word 'reserved'. This entry is a word and a number, and the word is not 'reserved'.",
        Category: DiagnosticCategory.Dec,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("word", SlotKind.Name), new Slot("count", SlotKind.Text)]);
}