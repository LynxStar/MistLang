#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static int Describe(System.ValueTuple<int, string, bool> args)
    {
        return 3;
    }
    public static void Main(string[] cmdArgs)
    {
        int arity = Program.Describe(new System.ValueTuple<int, string, bool>(1, "x", true));
        Console.WriteLine(("arity=" + MistText.Format(arity)));
    }
}
