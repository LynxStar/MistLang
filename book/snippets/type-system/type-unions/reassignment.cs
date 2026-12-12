using global::Standard;

namespace Snippet;

public class Program
{
    public static void Main(string[] args)
    {
        Union_Int32_String value = 1;
        global::System.Console.WriteLine($"before: assigned int");
        value = "switched";
        {
            if (value.AsStringOrNull is string s)
            {
                global::System.Console.WriteLine($"after: {s}");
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
