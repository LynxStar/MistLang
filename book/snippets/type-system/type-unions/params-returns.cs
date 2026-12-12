using global::Standard;

namespace Snippet;

public class Program
{
    private static void Describe(Union_Int32_String value)
    {
        {
            if (value.AsInt32OrNull is int n)
            {
                global::System.Console.WriteLine(global::System.FormattableString.Invariant($"  int: {n}"));
            }
        }
        {
            if (value.AsStringOrNull is string s)
            {
                global::System.Console.WriteLine($"  string: {s}");
            }
        }
    }

    private static Union_Int32_String GetValue(bool useInt)
    {
        if (useInt)
        {
            return 100;
        }
        return "hello";
    }

    public static void Main(string[] args)
    {
        global::Snippet.Program.Describe(7);
        global::Snippet.Program.Describe("Mist");
        Union_Int32_String result = global::Snippet.Program.GetValue(true);
        global::System.Console.WriteLine($"GetValue(true) returned a value");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
