using Standard;
using System.Collections.Generic;

namespace Aliases;

public class Program
{
    public static void Main()
    {
        int raw = 42;
        int account = raw;
        Dictionary<int, string> names = new Dictionary<int, string>();
        names.Add(account, "Ada");
        Dictionary<int, string> lookup = names;
        System.Console.WriteLine(lookup[account]);
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
