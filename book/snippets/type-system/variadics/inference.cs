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
        int a = Program.Describe(new System.ValueTuple<int, string, bool>(1, "x", true));
        int b = Program.Describe(new System.ValueTuple<int, string, bool>(1, "x", true));
        string t3 = MistText.Format(a);
        string t4 = MistText.Format(b);
        Console.WriteLine(((t3 + " ") + t4));
    }
}
