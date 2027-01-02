using System.Collections.Immutable;

namespace Mist.Common.Diagnostics;

public sealed class RegistryIndex
{
    private readonly RegistryNumbers numbers;

    internal RegistryIndex(ImmutableArray<RegistryEntry> entries, ImmutableArray<Tombstone> tombstones)
    {
        Entries = entries;
        Tombstones = tombstones;
        numbers = new RegistryNumbers([.. entries.Select(entry => entry.Descriptor.Number.Value)]);
    }

    public ImmutableArray<RegistryEntry> Entries { get; }

    public ImmutableArray<Tombstone> Tombstones { get; }

    public IEnumerable<MistDiagnostic> Descriptors => Entries.Select(entry => entry.Descriptor);

    public bool TryGet(DiagnosticNumber number, out MistDiagnostic descriptor)
    {
        var position = numbers.PositionOf(number.Value);
        descriptor = DescriptorAt(position)!;
        return position is not null;
    }

    public MistDiagnostic? Find(string code)
    {
        return DescriptorAt(numbers.Find(code));
    }

    public IEnumerable<MistDiagnostic> InCategory(DiagnosticCategory category)
    {
        var wanted = category.ToString();
        return Descriptors.Where(descriptor => RegistryVocabulary.IsSameCategory(descriptor.Category.ToString(), wanted));
    }

    public ImmutableArray<string> Validate()
    {
        return RegistryValidator.Validate(Entries, Tombstones);
    }

    private MistDiagnostic? DescriptorAt(int? position)
    {
        return position is { } found ? Entries[found].Descriptor : null;
    }
}