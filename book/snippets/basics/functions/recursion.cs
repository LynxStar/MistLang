#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static int Factorial(int n)
    {
        if ((n <= 1))
        {
            return 1;
        }
        return (n * Program.Factorial((n - 1)));
    }
    public static void Main(string[] args)
    {
        Console.WriteLine(("5! = " + MistText.Format(Program.Factorial(5))));
        Console.WriteLine(("10! = " + MistText.Format(Program.Factorial(10))));
    }
}
