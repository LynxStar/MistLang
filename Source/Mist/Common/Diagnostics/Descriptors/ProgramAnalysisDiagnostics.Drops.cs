#pragma warning disable IDE0130
namespace Mist.Common.Diagnostics;
#pragma warning restore IDE0130

public static partial class ProgramAnalysisDiagnostics
{
    public static readonly MistDiagnostic BaseDropObligation = new(
        DiagnosticNumber.Mint("MIST0573"),
        Title: "Drop obligation differs from the base's",
        Template: "{discipline} class '{type}' cannot derive from {baseDiscipline} class '{base}': {reason}.",
        Description: "Whether a value is dropped at the end of its scope follows the discipline of the type it is held as, and a linear or relevant value must be dropped there while an affine, owned or ordinary one need not be. A class and its base must agree on that obligation: a subclass that must be dropped, held as a base that need not be, would never release what it holds, and a subclass that need not be dropped would never release the fields its base must. Give the class the discipline of its base, or derive it from a base of its own discipline.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("discipline", SlotKind.Enum), new Slot("type", SlotKind.Type), new Slot("baseDiscipline", SlotKind.Enum), new Slot("base", SlotKind.Type), new Slot("reason", SlotKind.Name)]);
}