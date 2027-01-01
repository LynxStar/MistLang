#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        object u = ((object)42);
        Console.WriteLine(MistText.Format(u));
        object t2 = ((object)"hello");
        u = t2;
        Console.WriteLine(MistText.Format(u));
        object t4 = ((object)true);
        u = t4;
        Console.WriteLine(MistText.Format(u));
    }
}
