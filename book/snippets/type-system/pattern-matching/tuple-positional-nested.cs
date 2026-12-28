#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        System.ValueTuple<System.ValueTuple<int, int>, string> nested = new System.ValueTuple<System.ValueTuple<int, int>, string>(new System.ValueTuple<int, int>(1, 2), "label");
        System.ValueTuple<System.ValueTuple<int, int>, string> t2 = nested;
        System.ValueTuple<int, int> t3 = t2.Item1;
        if ((((t3.Item1 > 0) && (t3.Item2 > 0)) && (t2.Item2 == "label")))
        {
            Console.WriteLine("nested tuple: both positive with label");
        }
    }
}
