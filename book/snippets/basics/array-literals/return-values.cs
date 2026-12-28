#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    private static int[] GetDefaults()
    {
        int[] t1 = new int[3];
        t1[0] = 10;
        t1[1] = 20;
        t1[2] = 30;
        return t1;
    }
    public static void Main(string[] args)
    {
        int[] values = Program.GetDefaults();
        Console.WriteLine(("Count: " + MistText.Format(values.Length)));
    }
}
