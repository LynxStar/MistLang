#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class FrozenDemo
{
    public static void FreezeAndRead(Pair p)
    {
        int sum = (p.X + p.Y);
        Console.WriteLine(("frozen sum=" + MistText.Format(sum)));
    }
    public static void Run()
    {
        Pair p = new Pair(5, 10);
        FrozenDemo.FreezeAndRead(p);
        p.SetX(50);
        Console.WriteLine(("after thaw=" + p.Describe()));
    }
}
