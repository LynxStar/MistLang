#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Board(string code)
    {
        Console.WriteLine(("Boarding for " + code));
    }
    public static void Route(string text, string known)
    {
        if ((text == "LHR"))
        {
            Program.Board(text);
        }
        if ((text == known))
        {
            Program.Board(text);
        }
        string code = "DEF";
        if (MistRegexPatterns.Match_pattern0(text))
        {
            code = text;
        }
        Program.Board(code);
    }
    public static void Main(string[] args)
    {
        string t1 = "LHR";
        Program.Route("LHR", t1);
    }
}
