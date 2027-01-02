namespace Mist.Common.Diagnostics;

internal enum SlotShape
{
    Name,
    Type,
    Symbol,
    Path,
    Quantity,
    Boolean,
    Enum,
    Text,
    Sequence,
    Optional,
}

internal interface ISlotContent
{
    SlotShape Shape { get; }

    string? Text { get; }

    string? Spelling { get; }

    string? Identity { get; }

    string Digits { get; }

    bool Flag { get; }

    ISlotContent? Present { get; }

    int ItemCount { get; }

    ISlotContent? Item(int index);
}

internal static class SlotProjection
{
    public static void Write(IJsonSink sink, ISlotContent? content)
    {
        if(content is { } value)
        {
            WriteValue(sink, value);
        }
    }

    private static void WriteValue(IJsonSink sink, ISlotContent value)
    {
        var shape = value.Shape;
        switch(shape)
        {
            case SlotShape.Type:
            case SlotShape.Symbol:
                sink.StartObject();
                JsonFields.Text(sink, "spelling", value.Spelling);
                JsonFields.Text(sink, "identity", value.Identity);
                sink.EndObject();
                break;
            case SlotShape.Enum:
                sink.Text(JsonFields.Token(value.Text));
                break;
            case SlotShape.Quantity:
                sink.Digits(value.Digits);
                break;
            case SlotShape.Boolean:
                sink.Flag(value.Flag);
                break;
            case SlotShape.Sequence:
                WriteItems(sink, value);
                break;
            case SlotShape.Optional:
                if(value.Present is { } present)
                {
                    WriteValue(sink, present);
                }
                else
                {
                    sink.Nothing();
                }

                break;
            default:
                sink.Text(value.Text);
                break;
        }
    }

    private static void WriteItems(IJsonSink sink, ISlotContent sequence)
    {
        sink.StartArray();
        var count = sequence.ItemCount;
        for(var i = 0; i < count; i++)
        {
            Write(sink, sequence.Item(i));
        }

        sink.EndArray();
    }
}