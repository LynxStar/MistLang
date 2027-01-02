namespace Mist.Common.Diagnostics;

public static class SeverityPolicy
{
    public static (DiagnosticSeverity Effective, string? Reason) Apply(MistDiagnostic descriptor, DiagnosticPolicy policy)
    {
        var result = DiagnosticAdmission.Apply(descriptor.Policy == PolicyClass.Fixed,
            (int)descriptor.DefaultSeverity, (int)DiagnosticSeverity.Error, descriptor.Number.Value, policy);
        return ((DiagnosticSeverity)result.Effective, result.Reason);
    }
}