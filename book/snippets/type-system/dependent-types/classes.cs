#nullable enable annotations
using Console = System.Console;
public static class __MistEntry
{
    public static int Main(string[] args)
    {
        Console.WriteLine(new Snippet.TypedBuffer_Of_Int32_And_Runtime_Int32(7, 4).Describe());
        return 0;
    }
}

#nullable enable annotations
namespace Snippet;
public class TypedBuffer_Of_Int32_And_Runtime_Int32
{
    public int Value;
    internal int __value_Snippet_TypedBuffer____Size;
    public TypedBuffer_Of_Int32_And_Runtime_Int32(int value, int Size)
    {
        this.__value_Snippet_TypedBuffer____Size = Size;
        this.Value = value;
    }
    public string Describe()
    {
        string t2 = MistText.Format(this.__value_Snippet_TypedBuffer____Size);
        string t4 = MistText.Format(this.Value);
        return (((("TypedBuffer<" + t2) + ">(value=") + t4) + ")");
    }
}
