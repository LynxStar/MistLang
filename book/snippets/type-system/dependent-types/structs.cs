#nullable enable annotations
using Console = System.Console;
public static class __MistEntry
{
    public static int Main(string[] args)
    {
        Snippet.FixedSpan_Of_Runtime_Int32 t1 = new Snippet.FixedSpan_Of_Runtime_Int32(8);
        Console.WriteLine(MistText.Format(((object)t1.GetLength())));
        return 0;
    }
}

#nullable enable annotations
namespace Snippet;
public struct FixedSpan_Of_Runtime_Int32
{
    internal int __value_Snippet_FixedSpan___Length;
    public readonly int GetLength()
    {
        return this.__value_Snippet_FixedSpan___Length;
    }
    public FixedSpan_Of_Runtime_Int32(int Length)
    {
        this.__value_Snippet_FixedSpan___Length = Length;
    }
    public override string ToString()
    {
        return "Snippet.FixedSpan";
    }
}
