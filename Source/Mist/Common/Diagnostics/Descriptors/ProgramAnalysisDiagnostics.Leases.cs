#pragma warning disable IDE0130
namespace Mist.Common.Diagnostics;
#pragma warning restore IDE0130

public static partial class ProgramAnalysisDiagnostics
{
    public static readonly MistDiagnostic WriteThroughReadingLease = new(
        DiagnosticNumber.Mint("MIST0570"),
        Title: "Write through a read-only lease",
        Template: "Cannot {action} '{location}': it is reached through {lease}, and a {tier} lease lends its value only to be read.",
        Description: "A 'frozen' or 'readonly ref' lease lends an owned value without ownership and promises its lender that nothing changes the value while the lease lasts, its fields at every depth included. Assigning to a field reached through the lease, updating one with a compound assignment or an increment, exchanging one, or taking a writable reference to one would change the lender's value. Take the value 'borrowed' to change it in place, or clone it into an owned local and change the copy.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("action", SlotKind.Enum), new Slot("location", SlotKind.Name), new Slot("lease", SlotKind.Name), new Slot("tier", SlotKind.Enum)]);

    public static readonly MistDiagnostic OwnedLocationAliasedByRef = new(
        DiagnosticNumber.Mint("MIST0614"),
        Title: "By-reference alias to owned storage",
        Template: "Cannot alias '{place}' by reference because the alias carries no ownership tier to keep the owned value in place.",
        Description: "A writable 'ref' local or a 'ref' or 'readonly ref' result cannot alias a location holding an owned value or a field of an owned value. Use a 'readonly ref' local to view a copyable field in scope, or pass the owned slot to a 'borrowed ref' parameter.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("place", SlotKind.Name)]);

    public static readonly MistDiagnostic RefResultOutlivesFieldGrant = new(
        DiagnosticNumber.Mint("MIST0615"),
        Title: "Ref result may outlive field grant",
        Template: "Cannot give '{member}' reference access to '{place}' because its result could alias the field after the call's grant ends.",
        Description: "A member that returns by reference may return an alias to a field it reached through its receiver or a reference argument. The field's grant ends when the call returns. Pass the field by value or call a member that returns a value.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("member", SlotKind.Name), new Slot("place", SlotKind.Name)]);

    public static readonly MistDiagnostic HolderTierInsufficient = new(
        DiagnosticNumber.Mint("MIST0616"),
        Title: "Insufficient access for ownership operation",
        Template: "Cannot {action} '{place}' with {available} access: this operation needs at least {required} access.",
        Description: "An ownership operation needs more access than this holder provides. Use an operation the current tier allows, or obtain a tier that allows the operation.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("action", SlotKind.Enum), new Slot("place", SlotKind.Name), new Slot("available", SlotKind.Enum), new Slot("required", SlotKind.Enum)]);

    public static readonly MistDiagnostic IncompatibleLocalLend = new(
        DiagnosticNumber.Mint("MIST0617"),
        Title: "Incompatible lend to a binding",
        Template: "Cannot lend {available} '{place}' to binding '{binding}': this lend needs at least {required} access.",
        Description: "A lease binding is initialized from a value whose holder provides too little access for the lend. Lend from a holder with sufficient access, or use a weaker lend.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("available", SlotKind.Enum), new Slot("place", SlotKind.Name), new Slot("required", SlotKind.Enum), new Slot("binding", SlotKind.Name)]);

    public static readonly MistDiagnostic EffectiveThisTierInsufficient = new(
        DiagnosticNumber.Mint("MIST0618"),
        Title: "Insufficient receiver access in a body",
        Template: "Cannot {action} '{place}' in {scope}: this body holds 'this' at {available}, and the operation needs at least {required} access.",
        Description: "The effective receiver tier of this body is lower than the tier the operation needs. Use an operation that the receiver tier allows, or use a member that can hold the receiver at a sufficient tier.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("action", SlotKind.Enum), new Slot("place", SlotKind.Name), new Slot("scope", SlotKind.Name), new Slot("available", SlotKind.Enum), new Slot("required", SlotKind.Enum)]);

    public static readonly MistDiagnostic LeaseNameReassigned = new(
        DiagnosticNumber.Mint("MIST0622"),
        Title: "Lease name reassigned",
        Template: "Cannot assign to '{name}': it is a {tier} lease name and cannot be rebound.",
        Description: "A lease name keeps the source it was bound to for its entire scope. Declare another lease to borrow a different value.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("name", SlotKind.Name), new Slot("tier", SlotKind.Enum)]);

    public static readonly MistDiagnostic CapturedValue = new(
        DiagnosticNumber.Mint("MIST0624"),
        Title: "Disciplined value captured",
        Template: "Cannot capture {value}{tier? at {tier} access} in this {closure}: {reason}.",
        Description: "Capturing an owned receiver or a value held by a context lease would let the capture keep access beyond the value's lifetime or lease. Pass it to a parameter with a matching tier or avoid the capture.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("value", SlotKind.Name), new Slot("tier", SlotKind.Optional, SlotKind.Enum), new Slot("closure", SlotKind.Enum), new Slot("reason", SlotKind.Name)],
        Related: [DiagnosticNumber.Mint("MIST0269")]);
}