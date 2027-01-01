#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class BorrowedDemo
{
    public static void MutatePair(Pair p)
    {
        p.SetX(999);
        Console.WriteLine(("borrowed mutated=" + p.Describe()));
    }
    public static void Run()
    {
        Pair p = new Pair(1, 2);
        BorrowedDemo.MutatePair(p);
        Console.WriteLine(("owner after return=" + p.Describe()));
    }
}
