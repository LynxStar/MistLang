#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        System.Nullable<int> opt = new System.Nullable<int>(42);
        System.Nullable<int> shorthand = opt;
        Console.WriteLine(("opt=" + (opt.HasValue ? MistText.Format(opt.Value) : "Void")));
        Console.WriteLine(("shorthand=" + (shorthand.HasValue ? MistText.Format(shorthand.Value) : "Void")));
    }
}
