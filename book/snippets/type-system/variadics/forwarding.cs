#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static int Apply(System.Func<int, int, int, int> f, System.ValueTuple<int, int, int> args)
    {
        System.ValueTuple<int, int, int> t2 = args;
        return f(t2.Item1, t2.Item2, t2.Item3);
    }
    public static void Main(string[] cmdArgs)
    {
        System.Func<int, int, int, int> add = (int a, int b, int c) =>
        {
            return ((a + b) + c);
        };
        int result = Program.Apply(add, new System.ValueTuple<int, int, int>(2, 3, 4));
        Console.WriteLine(("forward=" + MistText.Format(result)));
    }
}
