using System.Collections.Immutable;

namespace Mist.Common.Diagnostics;

internal static class RegistryValidator
{
    public static ImmutableArray<string> Validate(IEnumerable<RegistryEntry> entries, IEnumerable<Tombstone> tombstones)
    {
        IRegistryDeclaration[] declarations = [.. entries.Select(entry => new RegistryDeclaration(entry))];
        string[] retired = [.. tombstones.Select(tombstone => tombstone.Number.Value)];
        return RegistryRules.Validate(declarations, retired);
    }
}