#nullable enable annotations
using Console = System.Console;
namespace Snippet;
internal class Program
{
    public static void Main(string[] args)
    {
        object lang = new { Name = "Mist", Version = 1 };
        object t1 = lang;
        string t2 = ((string)t1.GetType().GetProperty("Name").GetValue(t1));
        object t3 = lang;
        string t5 = MistText.Format(((int)t3.GetType().GetProperty("Version").GetValue(t3)));
        Console.WriteLine(((("Name=" + t2) + " Version=") + t5));
    }
}
