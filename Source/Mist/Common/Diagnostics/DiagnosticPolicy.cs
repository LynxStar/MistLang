using System.Collections.Immutable;
using Mist.ProgramModel.Contracts.Diagnostics;

namespace Mist.Common.Diagnostics;

/// Applies <see cref="PolicyClass"/> permissions; disabling an Optional rule prevents it from running.
public sealed record DiagnosticPolicy(
    bool PromoteAllWarnings,
    ImmutableHashSet<DiagnosticNumber> Promoted,
    ImmutableHashSet<DiagnosticNumber> Disabled,
    ImmutableHashSet<DiagnosticNumber> Enabled) : IDiagnosticPolicyLookup
{
    public string PromotionSource { get; init; } = "mist.toml";

    public static readonly DiagnosticPolicy Default = new(false, [], [], []);

    public bool IsEnabled(MistDiagnostic descriptor)
    {
        return DiagnosticAdmission.IsEnabled(descriptor.Policy == PolicyClass.Optional,
            descriptor.EnabledByDefault, descriptor.Number.Value, this);
    }

    bool IDiagnosticPolicyLookup.IsDisabled(string number)
    {
        return Disabled.Contains(DiagnosticNumber.Mint(number));
    }

    bool IDiagnosticPolicyLookup.IsExplicitlyEnabled(string number)
    {
        return Enabled.Contains(DiagnosticNumber.Mint(number));
    }

    bool IDiagnosticPolicyLookup.IsPromoted(string number)
    {
        return Promoted.Contains(DiagnosticNumber.Mint(number));
    }
}