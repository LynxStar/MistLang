#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        string input = "hello";
        string t1 = input;
        string category = (MistRegexPatterns.Match_pattern0(t1) ? "number" : (MistRegexPatterns.Match_pattern1(t1) ? "lowercase" : (MistRegexPatterns.Match_pattern2(t1) ? "uppercase" : "other")));
        string t7 = category;
        Console.WriteLine(((("'" + input) + "' is ") + t7));
    }
}
