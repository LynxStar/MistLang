using Mist.ProgramModel.Contracts.Diagnostics;

namespace Mist.Common.Diagnostics;

public struct AdmissionSettings
{
    public bool PromoteAll { get; }
    public IDiagnosticNumberSet Promoted { get; }
    public IDiagnosticNumberSet Disabled { get; }
    public IDiagnosticNumberSet Enabled { get; }
    public string Source { get; }

    public AdmissionSettings(bool all, IDiagnosticNumberSet promoted, IDiagnosticNumberSet disabled,
        IDiagnosticNumberSet enabled, string source)
    {
        PromoteAll = all;
        Promoted = promoted;
        Disabled = disabled;
        Enabled = enabled;
        Source = source;
    }

    public AdmissionSettings WithOverrides(bool? all, IDiagnosticNumberSet? promoted,
        IDiagnosticNumberSet disabled, IDiagnosticNumberSet enabled, IDiagnosticNumberSet empty)
    {
        var blanket = PromoteAll;
        var listed = Promoted;
        var origin = Source;
        if(all is bool flag)
        {
            blanket = flag;
            listed = empty;
            origin = "command line";
        }

        if(promoted is IDiagnosticNumberSet numbers)
        {
            listed = numbers;
            origin = "command line";
        }

        return new AdmissionSettings(blanket, listed,
            Disabled.Union(disabled).Except(enabled),
            Enabled.Union(enabled).Except(disabled), origin);
    }
}

public readonly struct AdmissionSeverity
{
    public int Effective { get; }
    public string? Reason { get; }

    public AdmissionSeverity(int effective, string? reason)
    {
        Effective = effective;
        Reason = reason;
    }
}

public static class DiagnosticAdmission
{
    public static bool IsEnabled(bool optional, bool enabledByDefault, string number, IDiagnosticPolicyLookup policy)
    {
        if(!optional)
        {
            return true;
        }

        if(enabledByDefault)
        {
            return !policy.IsDisabled(number);
        }

        return policy.IsExplicitlyEnabled(number);
    }

    public static AdmissionSeverity Apply(bool fixedRule, int severity, int error, string number, IDiagnosticPolicyLookup policy)
    {
        if(fixedRule || severity == error)
        {
            return new AdmissionSeverity(severity, null);
        }

        if(policy.IsPromoted(number))
        {
            return new AdmissionSeverity(error, $"promoted to an error by warnings_as_errors naming {number} in {policy.PromotionSource}");
        }

        if(policy.PromoteAllWarnings)
        {
            return new AdmissionSeverity(error, $"promoted to an error by warnings_as_errors = true in {policy.PromotionSource}");
        }

        return new AdmissionSeverity(severity, null);
    }
}