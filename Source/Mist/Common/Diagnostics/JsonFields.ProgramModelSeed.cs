using System.Text.Json;

namespace Mist.Common.Diagnostics;

internal interface IJsonSink
{
    void StartObject();

    void EndObject();

    void StartArray();

    void EndArray();

    void Name(string name);

    void Text(string? value);

    void Number(int value);

    void Digits(string value);

    void Flag(bool value);

    void Nothing();
}

internal static class JsonFields
{
    public static string? Token(string? name)
    {
        if(name is { } written)
        {
            return JsonNamingPolicy.CamelCase.ConvertName(written);
        }

        return null;
    }

    public static void Text(IJsonSink sink, string name, string? value)
    {
        sink.Name(name);
        sink.Text(value);
    }

    public static void Number(IJsonSink sink, string name, int value)
    {
        sink.Name(name);
        sink.Number(value);
    }

    public static void Flag(IJsonSink sink, string name, bool value)
    {
        sink.Name(name);
        sink.Flag(value);
    }

    public static void OpenObject(IJsonSink sink, string name)
    {
        sink.Name(name);
        sink.StartObject();
    }

    public static void OpenArray(IJsonSink sink, string name)
    {
        sink.Name(name);
        sink.StartArray();
    }
}