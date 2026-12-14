using global::Standard;

namespace Snippet;

public class Program
{
    public static void Describe(object value)
    {
        {
            if (value is int i)
            {
                global::System.Console.WriteLine(global::System.FormattableString.Invariant($"int: {i}"));
            }
        }
        {
            if (value is string s)
            {
                global::System.Console.WriteLine($"string: {s}");
            }
        }
        {
            if (value is bool b)
            {
                global::System.Console.WriteLine($"bool: {b}");
            }
        }
    }

    public static void Main()
    {
        Describe(7);
        Describe("ready");
        Describe(true);
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
