using global::Standard;

namespace Snippet;

public class Program
{
    private static void Describe(object value)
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
    }

    public static void Main(string[] args)
    {
        Describe(42);
        Describe("mist");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
