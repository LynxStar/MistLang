using global::Standard;
using global::System.Collections.Generic;

namespace Snippet;

public class Program
{
    public static void Main(string[] args)
    {
        global::System.Collections.Generic.Dictionary<string, int> dict = new global::System.Collections.Generic.Dictionary<string, int>();
        dict.Add("hello", 42);
        if (dict.ContainsKey("hello"))
        {
            int value = dict["hello"];
            global::System.Console.WriteLine(global::System.FormattableString.Invariant($"Found={value}"));
        }
        string? name = "Mist";
        {
            if (name is string s)
            {
                global::System.Console.WriteLine($"Name={s}");
            }
        }
        string? empty = null;
        {
            if (empty is string e)
            {
                global::System.Console.WriteLine($"Unreachable={e}");
            }
            else
            {
                global::System.Console.WriteLine("Value=void");
            }
        }
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
