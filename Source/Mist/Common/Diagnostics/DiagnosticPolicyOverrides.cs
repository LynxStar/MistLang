using System.Collections.Immutable;
using Mist.ProgramModel.Contracts.Diagnostics;

namespace Mist.Common.Diagnostics;

public sealed record DiagnosticPolicyOverrides(
    bool? PromoteAll = null,
    ImmutableHashSet<DiagnosticNumber>? Promoted = null,
    ImmutableHashSet<DiagnosticNumber>? Disabled = null,
    ImmutableHashSet<DiagnosticNumber>? Enabled = null)
{
    public DiagnosticPolicy Apply(DiagnosticPolicy manifest)
    {
        var settings = new AdmissionSettings(manifest.PromoteAllWarnings, new Numbers(manifest.Promoted),
            new Numbers(manifest.Disabled), new Numbers(manifest.Enabled), manifest.PromotionSource);
        var merged = settings.WithOverrides(PromoteAll, Promoted is null ? null : new Numbers(Promoted),
            new Numbers(Disabled ?? []), new Numbers(Enabled ?? []), new Numbers([]));
        return new DiagnosticPolicy(merged.PromoteAll, ((Numbers)merged.Promoted).Values,
            ((Numbers)merged.Disabled).Values, ((Numbers)merged.Enabled).Values)
        {
            PromotionSource = merged.Source,
        };
    }

    private sealed class Numbers(ImmutableHashSet<DiagnosticNumber> values) : IDiagnosticNumberSet
    {
        public ImmutableHashSet<DiagnosticNumber> Values { get; } = values;

        public IDiagnosticNumberSet Union(IDiagnosticNumberSet other)
        {
            return new Numbers(Values.Union(((Numbers)other).Values));
        }

        public IDiagnosticNumberSet Except(IDiagnosticNumberSet other)
        {
            return new Numbers(Values.Except(((Numbers)other).Values));
        }
    }
}