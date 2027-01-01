#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        byte level = unchecked((byte)250);
        byte step = unchecked((byte)10);
        level = ((byte)(level + step));
        Console.WriteLine(("level is " + MistText.Format(level)));
        byte top = unchecked((byte)255);
        top = ((byte)(top + 1));
        Console.WriteLine(("top is " + MistText.Format(top)));
    }
}
