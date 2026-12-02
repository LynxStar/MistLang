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
}