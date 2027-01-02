namespace Mist.Common.Diagnostics;

internal sealed class OccurrenceReading(Diagnostic diagnostic) : IOccurrenceContent
{
    public int Ordinal => diagnostic.Ordinal;

    public string? Code => diagnostic.Number.Value;

    public string? Title => diagnostic.Descriptor.Title;

    public string? Category => diagnostic.Descriptor.Category.Token();

    public string Policy => diagnostic.Descriptor.Policy.ToString();

    public string DefaultSeverity => diagnostic.DefaultSeverity.ToString();

    public string EffectiveSeverity => diagnostic.Severity.ToString();

    public int Severity => (int)diagnostic.Severity;

    public string? SeverityReason => diagnostic.SeverityReason;

    public string? Message => diagnostic.Message;

    public int SlotCount => diagnostic.Descriptor.Slots.Length;

    public int ArgumentCount => diagnostic.Arguments.Length;

    public IPlace Location => new PlaceContent(diagnostic.Location);

    public int RelatedCount => diagnostic.Related.Length;

    public int FrameCount => diagnostic.Frames.Length;

    public int? Cause => diagnostic.Cause;

    public IProviderContent? Native => diagnostic.Native is { } native ? new ProviderReading(native) : null;

    public string Stage => diagnostic.Stage.ToString();

    public string SlotName(int index)
    {
        return diagnostic.Descriptor.Slots[index].Name;
    }

    public ISlotContent? Argument(int index)
    {
        return SlotContent.Of(diagnostic.Arguments[index]);
    }

    public string RelatedRole(int index)
    {
        return diagnostic.Related[index].Role.ToString();
    }

    public IPlace RelatedLocation(int index)
    {
        return new PlaceContent(diagnostic.Related[index].Location);
    }

    public IFrameContent Frame(int index)
    {
        return new FrameContent(diagnostic.Frames[index]);
    }
}

internal sealed class ProviderReading(ProviderCode native) : IProviderContent
{
    public string? Provider => native.Provider;

    public string? Code => native.Code;

    public string? Severity => native.NativeSeverity.ToString();
}