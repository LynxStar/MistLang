#nullable enable annotations
using Console = System.Console;
namespace Snippet;
internal class Program
{
    public static void Main(string[] args)
    {
        Pair_Of_Int32 intPair = new Pair_Of_Int32(1, 2);
        Pair_Of_String strPair = new Pair_Of_String("hello", "world");
        Console.WriteLine(intPair.Describe());
        Console.WriteLine(strPair.Describe());
    }
}

#nullable enable annotations
namespace Snippet;
internal class Pair_Of_Int32
{
    public int First;
    public int Second;
    public Pair_Of_Int32(int first, int second)
    {
        this.First = first;
        this.Second = second;
    }
    public string Describe()
    {
        string t2 = MistText.Format(this.First);
        string t4 = MistText.Format(this.Second);
        return (((("Pair(" + t2) + ", ") + t4) + ")");
    }
}

#nullable enable annotations
namespace Snippet;
internal class Pair_Of_String
{
    public string First;
    public string Second;
    public Pair_Of_String(string first, string second)
    {
        this.First = first;
        this.Second = second;
    }
    public string Describe()
    {
        string t1 = this.First;
        string t2 = this.Second;
        return (((("Pair(" + t1) + ", ") + t2) + ")");
    }
}
