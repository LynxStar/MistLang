using global::Standard;

namespace Snippet;

public class Program
{
    public static void Main(string[] args)
    {
        int? opt = 42;
        int? shorthand = opt;
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"opt={(object?)opt ?? "Void"}"));
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"shorthand={(object?)shorthand ?? "Void"}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
