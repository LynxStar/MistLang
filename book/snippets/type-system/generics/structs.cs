#nullable enable annotations
using Console = System.Console;
public static class __MistEntry
{
    public static int Main(string[] args)
    {
        Snippet.Pair_Of_Int32_And_String t1 = new Snippet.Pair_Of_Int32_And_String(1, "one");
        Console.WriteLine(t1.Describe());
        return 0;
    }
}

#nullable enable annotations
namespace Snippet;
public struct Pair_Of_Int32_And_String
{
    public int First;
    public string Second;
    public Pair_Of_Int32_And_String(int first, string second)
    {
        this.First = first;
        this.Second = second;
    }
    public readonly string Describe()
    {
        string t2 = MistText.Format(this.First);
        string t3 = this.Second;
        return (((("(" + t2) + ", ") + t3) + ")");
    }
}
