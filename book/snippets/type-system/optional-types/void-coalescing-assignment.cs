using global::Standard;

namespace Snippet;

public class Program
{
    public static void Main(string[] args)
    {
        int? x = null;
        x ??= 100;
        int narrowed = x.Value;
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"x={x.Value}"));
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"narrowed={narrowed}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
