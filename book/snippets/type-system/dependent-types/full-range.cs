#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main()
    {
        object t1 = ((object)18446744073709551615);
        Console.WriteLine(MistText.Format(t1));
    }
}
