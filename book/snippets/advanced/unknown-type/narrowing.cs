using global::Standard;

namespace Snippet;

public class Program
{
    public static void Main(string[] args)
    {
        object maybeInt = 17;
        {
            if (maybeInt is int narrowed)
            {
                int doubled = narrowed + narrowed;
                global::System.Console.WriteLine(global::System.FormattableString.Invariant($"narrowed int doubled: {doubled}"));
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
