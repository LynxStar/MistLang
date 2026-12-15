#pragma warning disable IDE0130
namespace Mist.Common.Diagnostics;
#pragma warning restore IDE0130

public static partial class ProgramAnalysisDiagnostics
{
    public static readonly MistDiagnostic OwnedValueTypeArgument = new(
        DiagnosticNumber.Mint("MIST0536"),
        Title: "Owned value for unconstrained parameter",
        Template: "Cannot close type parameter '{parameter}' with the owned type '{type}': '{parameter}' is not constrained 'owned', 'linear' or 'affine', so the generic code treats its values as shared references.",
        Description: "Generic code over a type parameter with no ownership constraint may copy, store and hand out its values freely, so an owned value given to it would gain a second holder. Constrain the parameter 'owned', 'linear' or 'affine', or hold the owned value in a type written for it. Generic containers of owned values wait on generic disciplines.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("type", SlotKind.Type), new Slot("parameter", SlotKind.Name)]);

    public static readonly MistDiagnostic TypeArgumentNotHoldable = new(
        DiagnosticNumber.Mint("MIST0537"),
        Title: "Unholdable type argument",
        Template: "Cannot close type parameter '{parameter}' of '{owner}' with '{type}': '{owner}' holds what '{parameter}' stands for, so the argument must be an owned type, an unchangeable type or a type parameter constrained 'owned', 'linear' or 'affine'.",
        Description: "An owned type holds only values that are owned or cannot change, so each type argument it is closed with is held to the same rule as its fields. A changeable ordinary type would let a shared object hide inside an owned one. Supply an owned or unchangeable type argument.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("type", SlotKind.Type), new Slot("parameter", SlotKind.Name), new Slot("owner", SlotKind.Type)]);

    public static readonly MistDiagnostic OwnedValueElement = new(
        DiagnosticNumber.Mint("MIST0538"),
        Title: "Owned value in an ordinary container",
        Template: "{position} cannot be of the owned type '{type}': an array, a stack buffer or a function type is an ordinary type, which treats what it holds or passes as shared references.",
        Description: "An array, a stack buffer and a function type have no ownership of their own, so an owned value held in one, or passed through one, could be reached by more than one holder. Hold each owned value in an owned type of its own, or call a member that takes it with a tier.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("type", SlotKind.Type), new Slot("position", SlotKind.Enum)]);
}