#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static int Apply(int value, System.Func<int, int> transform)
    {
        return transform(value);
    }
    public static System.Func<int, int> MakeMultiplier(int factor)
    {
        System.Func<int, int> t4 = (int x) =>
        {
            return (x * factor);
        };
        return t4;
    }
    public static void Main(string[] args)
    {
        System.Func<int, int> t3 = (int x) =>
        {
            return (x + 5);
        };
        int result = Program.Apply(10, t3);
        Console.WriteLine(("Apply(10, x=>x+5)=" + MistText.Format(result)));
        System.Func<int, int> triple = Program.MakeMultiplier(3);
        Console.WriteLine(("triple(7)=" + MistText.Format(triple(7))));
    }
}
