using System.Text.Json;

namespace Mist.Common.Diagnostics;

internal sealed class Utf8JsonSink(Utf8JsonWriter writer) : IJsonSink
{
    public void StartObject()
    {
        writer.WriteStartObject();
    }

    public void EndObject()
    {
        writer.WriteEndObject();
    }

    public void StartArray()
    {
        writer.WriteStartArray();
    }

    public void EndArray()
    {
        writer.WriteEndArray();
    }

    public void Name(string name)
    {
        writer.WritePropertyName(name);
    }

    public void Text(string? value)
    {
        writer.WriteStringValue(value);
    }

    public void Number(int value)
    {
        writer.WriteNumberValue(value);
    }

    public void Digits(string value)
    {
        writer.WriteRawValue(value);
    }

    public void Flag(bool value)
    {
        writer.WriteBooleanValue(value);
    }

    public void Nothing()
    {
        writer.WriteNullValue();
    }
}