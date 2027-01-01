#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        System.Nullable<int> maybeInt = new System.Nullable<int>(42);
        string maybeStr = "hello";
        Console.WriteLine(("maybeInt=" + (maybeInt.HasValue ? MistText.Format(maybeInt.Value) : "Void")));
        Console.WriteLine(("maybeStr=" + ((maybeStr is not null) ? maybeStr : "Void")));
    }
}
