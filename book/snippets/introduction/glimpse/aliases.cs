#nullable enable annotations
using Console = System.Console;
namespace Aliases;
public class Program
{
    public static void Main()
    {
        int raw = 42;
        int account = raw;
        System.Collections.Generic.Dictionary<int, string> names = new System.Collections.Generic.Dictionary<int, string>();
        names.Add(account, "Ada");
        System.Collections.Generic.Dictionary<int, string> lookup = names;
        Console.WriteLine(lookup[account]);
    }
}
