#nullable enable annotations
using Console = System.Console;
namespace Patterns;
public class Program
{
    public static string Validate(string text)
    {
        string code = default(string);
        {
            string t1 = text;
            bool t3;
            if (MistRegexPatterns.Match_pattern0(t1))
            {
                code = t1;
                t3 = true;
            }
            else
            {
                t3 = false;
            }
            if (t3)
            {
                return code;
            }
        }
        return "Invalid airport code";
    }
    public static void Main()
    {
        Console.WriteLine(Program.Validate("LHR"));
        Console.WriteLine(Program.Validate("LH1"));
    }
}
