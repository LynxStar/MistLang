namespace Mist.Common.Diagnostics;

public static partial class ProgramAnalysisDiagnostics
{
    public static readonly MistDiagnostic InvalidPackedStorage = new(
        DiagnosticNumber.Mint("MIST0732"),
        Title: "Invalid packed storage",
        Template: "{reason}.",
        Description: "Packed storage requires stampable components and a layout that fits its declared byte length. Individual components cannot be borrowed.",
        Category: DiagnosticCategory.Typ,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("reason", SlotKind.Text)]);

    public static readonly MistDiagnostic LegacyFlagsSyntax = new(
        DiagnosticNumber.Mint("MIST0731"),
        Title: "Replaced flags syntax",
        Template: "{reason}.",
        Description: "Flags values use bitwise operators and member patterns rather than brackets or array literals.",
        Category: DiagnosticCategory.Typ,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("reason", SlotKind.Text)]);
}