using Mist.Backends.CSharpTranspiler.Emitter;

namespace Mist.Backends.CSharpTranspiler.Naming;

internal enum AttributeForm
{
    None,
    Short,
    Full,
}

internal readonly record struct TypeReference(string NamespaceName, string Name, AttributeForm Form = AttributeForm.None)
{
    public const char Open = '';
    public const char Separator = '';
    public const char Close = '';
    private const char ShortMark = '';
    private const char FullMark = '';

    public string FullName => NamespaceName.Length == 0
        ? IdentifierSpelling.Of(Name)
        : $"{IdentifierSpelling.Qualified(NamespaceName)}.{IdentifierSpelling.Of(Name)}";

    public string Encoded()
    {
        var mark = Form switch
        {
            AttributeForm.Short => ShortMark.ToString(),
            AttributeForm.Full => FullMark.ToString(),
            _ => "",
        };

        return $"{Open}{NamespaceName}{Separator}{Name}{mark}{Close}";
    }

    public static bool IsMarker(char c)
    {
        return c is >= Open and <= FullMark;
    }

    public static bool TryDecode(string text, int start, out TypeReference reference, out int length)
    {
        reference = default;
        length = 0;
        if(start >= text.Length || text[start] != Open)
        {
            return false;
        }

        var separator = text.IndexOf(Separator, start + 1);
        var close = text.IndexOf(Close, start + 1);
        if(separator < 0 || close < separator || text.IndexOf(Open, start + 1, close - start - 1) >= 0)
        {
            return false;
        }

        var name = text[(separator + 1)..close];
        var form = AttributeForm.None;
        if(name.Length > 0 && name[^1] is ShortMark or FullMark)
        {
            form = name[^1] == ShortMark ? AttributeForm.Short : AttributeForm.Full;
            name = name[..^1];
        }

        var namespaceName = text[(start + 1)..separator];
        if(name.Length == 0 || name.Any(IsMarker) || namespaceName.Any(IsMarker))
        {
            return false;
        }

        reference = new TypeReference(namespaceName, name, form);
        length = close - start + 1;
        return true;
    }
}