#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        System.Nullable<int> maybeInt = default(System.Nullable<int>);
        Console.WriteLine(("maybeInt=" + (maybeInt.HasValue ? MistText.Format(maybeInt.Value) : "Void")));
    }
}
