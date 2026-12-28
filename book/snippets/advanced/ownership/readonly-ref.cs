#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class ReadonlyRefDemo
{
    public static void ReadPair(in Pair p)
    {
        int sum = (p.X + p.Y);
        Console.WriteLine(("readonly ref sum=" + MistText.Format(sum)));
    }
    public static void Run()
    {
        Pair p = new Pair(3, 7);
        ReadonlyRefDemo.ReadPair(in p);
        p.SetX(100);
        Console.WriteLine(("after readonly ref=" + p.Describe()));
    }
}
