namespace Mist.Common.Diagnostics;

internal sealed class RegistryDeclaration(RegistryEntry entry) : IRegistryDeclaration
{
    private readonly MistDiagnostic descriptor = entry.Descriptor;

    public string Field => entry.Field;

    public string? Number => descriptor.Number.Value;

    public string Title => descriptor.Title;

    public string Template => descriptor.Template;

    public string Description => descriptor.Description;

    public string Category => descriptor.Category.ToString();

    public string Policy => descriptor.Policy.ToString();

    public string Severity => descriptor.DefaultSeverity.ToString();

    public int SlotCount => descriptor.Slots.Length;

    public int RelatedCount => descriptor.Related.Length;

    public string SlotName(int slot)
    {
        return descriptor.Slots[slot].Name;
    }

    public string SlotKind(int slot)
    {
        return descriptor.Slots[slot].Kind.ToString();
    }

    public string? Related(int position)
    {
        return descriptor.Related[position].Value;
    }
}