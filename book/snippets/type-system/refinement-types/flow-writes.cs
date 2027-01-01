#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static int Replacement()
    {
        return 7;
    }
    public static void NeedsTen(int value)
    {
        Console.WriteLine(("Still ten: " + MistText.Format(value)));
    }
    public static void Main(string[] args)
    {
        int x = 5;
        int y = (x * 2);
        x = Program.Replacement();
        Program.NeedsTen(y);
        Console.WriteLine(("x is now " + MistText.Format(x)));
    }
}
