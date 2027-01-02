namespace Mist.ProgramModel.Contracts.Diagnostics;

public interface IDiagnosticPolicyLookup
{
    bool PromoteAllWarnings { get; }
    string PromotionSource { get; }
    bool IsDisabled(string number);
    bool IsExplicitlyEnabled(string number);
    bool IsPromoted(string number);
}