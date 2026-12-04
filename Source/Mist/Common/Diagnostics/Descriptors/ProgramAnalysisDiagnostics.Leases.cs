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
}