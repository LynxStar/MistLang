#pragma warning disable IDE0130
namespace Mist.Common.Diagnostics;
#pragma warning restore IDE0130

public static partial class ProgramAnalysisDiagnostics
{
    public static readonly MistDiagnostic BaseDropObligation = new(
        DiagnosticNumber.Mint("MIST0573"),
        Title: "Drop obligation differs from the base's",
        Template: "{discipline} class '{type}' cannot derive from {baseDiscipline} class '{base}': {reason}.",
        Description: "A class and its base must agree on whether a value is dropped at scope exit. An affine class may derive from an unrestricted owned base only if the base offers no repeatable instance Drop(). A repeatable Drop allows the same affine value to be dropped twice through its base type.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("discipline", SlotKind.Enum), new Slot("type", SlotKind.Type), new Slot("baseDiscipline", SlotKind.Enum), new Slot("base", SlotKind.Type), new Slot("reason", SlotKind.Name)]);

    public static readonly MistDiagnostic DropMethodHasParameters = new(
        DiagnosticNumber.Mint("MIST0737"),
        Title: "Parameters on a Drop method",
        Template: "A method named 'Drop' cannot take parameters because 'Drop()' is the cleanup method the compiler calls. Give this method another name.",
        Description: "Mist reserves the method name 'Drop' for parameterless declarations. Remove the parameters to declare a cleanup method or rename the method and update its callers.",
        Category: DiagnosticCategory.Dec,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: []);
}