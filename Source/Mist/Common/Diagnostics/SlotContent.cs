using System.Globalization;

namespace Mist.Common.Diagnostics;

internal sealed class SlotContent : ISlotContent
{
    private readonly SlotValue value;

    private SlotContent(SlotValue value)
    {
        this.value = value;
    }

    public SlotShape Shape => (SlotShape)value.Kind;

    public string? Text => value switch
    {
        NameValue name => name.Name,
        PathValue path => path.Path,
        TextValue text => text.Text,
        EnumValue token => token.Token,
        _ => null,
    };

    public string? Spelling => value is TypeValue type ? type.Spelling : (value as SymbolValue)?.Spelling;

    public string? Identity => value is TypeValue type ? type.Identity : (value as SymbolValue)?.Identity;

    public string Digits => ((QuantityValue)value).Value.ToString(CultureInfo.InvariantCulture);

    public bool Flag => ((BooleanValue)value).Value;

    public int ItemCount => ((SequenceValue)value).Items.Length;

    public ISlotContent? Present => Of(((OptionalValue)value).Value);

    public static SlotContent? Of(SlotValue? value)
    {
        return value is null ? null : new SlotContent(value);
    }

    public ISlotContent? Item(int index)
    {
        return Of(((SequenceValue)value).Items[index]);
    }
}