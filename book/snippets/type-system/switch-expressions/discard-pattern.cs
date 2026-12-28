#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        int code = 99;
        int t1 = code;
        string meaning = ((t1 == 0) ? "Zero" : ((t1 == 1) ? "One" : "Other"));
        string t5 = MistText.Format(code);
        string t6 = meaning;
        Console.WriteLine(((("Code " + t5) + " => ") + t6));
        int code2 = 50;
        int t10 = code2;
        string meaning2 = ((t10 == 0) ? "Zero" : ((t10 == 1) ? "One" : "Other"));
        string t14 = MistText.Format(code2);
        string t15 = meaning2;
        Console.WriteLine(((("Code " + t14) + " => ") + t15));
    }
}
