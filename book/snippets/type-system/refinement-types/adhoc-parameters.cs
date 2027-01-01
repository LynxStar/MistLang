#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        int t1 = ((int)42);
        string result = Validator.Process(t1);
        Console.WriteLine(result);
        int t3 = ((int)5);
        int t4 = ((int)500);
        string range = Validator.Range(t3, t4);
        Console.WriteLine(range);
    }
}

#nullable enable annotations
namespace Snippet;
public class Validator
{
    public static string Process(int x)
    {
        return (("Process(" + MistText.Format(x)) + ") accepted");
    }
    public static string Range(int min, int max)
    {
        string t1 = MistText.Format(min);
        string t2 = MistText.Format(max);
        return (((("Range(" + t1) + ", ") + t2) + ") accepted");
    }
}
