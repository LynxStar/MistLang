#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static int Add2(int a, int b)
    {
        return (a + b);
    }
    public static void Main(string[] cmdArgs)
    {
        System.ValueTuple<int, int> pair = new System.ValueTuple<int, int>(10, 20);
        int result = Program.Add2(pair.Item1, pair.Item2);
        Console.WriteLine(("result=" + MistText.Format(result)));
    }
}
