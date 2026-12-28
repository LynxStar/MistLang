#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class MathUtils
{
    public static int Add(int a, int b)
    {
        return (a + b);
    }
    public static string Greet(string name)
    {
        return (("Hello, " + name) + "!");
    }
    public static void Main(string[] args)
    {
        int result = MathUtils.Add(3, 4);
        Console.WriteLine(("Add(3, 4) = " + MistText.Format(result)));
        Console.WriteLine(MathUtils.Greet("Mist"));
    }
}
