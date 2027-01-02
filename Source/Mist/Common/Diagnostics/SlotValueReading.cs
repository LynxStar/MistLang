namespace Mist.Common.Diagnostics;

internal sealed class SlotValueReading : ISlotValueReading
{
    private readonly SlotValue value;

    private SlotValueReading(SlotValue value)
    {
        this.value = value;
    }

    public int Kind => (int)value.Kind;

    public PayloadForm Form => value switch
    {
        OptionalValue => PayloadForm.Optional,
        SequenceValue => PayloadForm.Sequence,
        _ => PayloadForm.Single,
    };

    public int? ElementKind => value switch
    {
        OptionalValue optional => (int)optional.ElementKind,
        SequenceValue sequence => (int)sequence.ElementKind,
        _ => null,
    };

    public int? ItemCount => value switch
    {
        OptionalValue { Value: not null } => 1,
        SequenceValue { Items.IsDefault: true } => null,
        SequenceValue sequence => sequence.Items.Length,
        _ => 0,
    };

    public static SlotValueReading? Of(SlotValue? value)
    {
        return value is null ? null : new SlotValueReading(value);
    }

    public ISlotValueReading? Item(int index)
    {
        return Of(value is SequenceValue sequence ? sequence.Items[index] : (value as OptionalValue)?.Value);
    }
}