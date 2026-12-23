#pragma warning disable IDE0130
namespace Mist.Common.Diagnostics;
#pragma warning restore IDE0130

public static partial class ProgramAnalysisDiagnostics
{
    public static readonly MistDiagnostic StructBaseConstructorRequired = new(
        DiagnosticNumber.Mint("MIST0147"),
        Title: "Struct base constructor required",
        Template: "Struct '{base}' requires constructor arguments. Add ': base(...)' to the constructor of '{type}'.",
        Description: "A struct inherits from a struct whose constructor takes parameters, and the derived constructor forwards nothing to it, so the inherited state would be left unconstructed. Give the derived constructor a base initializer that supplies the arguments the ancestor requires.",
        Category: DiagnosticCategory.Dec,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("base", SlotKind.Type), new Slot("type", SlotKind.Type)]);

    public static readonly MistDiagnostic StructContainsItself = new(
        DiagnosticNumber.Mint("MIST0720"),
        Title: "Struct contains itself",
        Template: "{kind} '{member}' of '{type}' stores another '{type}' by value, so '{type}' has no finite size. Hold it through a reference instead, such as a class or an array.",
        Description: "A struct holds its fields, its stored properties and its base's storage inside itself, and so does every struct, tuple or optional among them. A struct that reaches itself this way, or a larger construction of itself, would need endless storage. Break the chain with a member that is a reference: a class, an array or another collection.",
        Category: DiagnosticCategory.Dec,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("kind", SlotKind.Enum), new Slot("member", SlotKind.Name), new Slot("type", SlotKind.Type)]);
}