using global::Standard;

namespace Snippet;

public class Program
{
    public static void Main(string[] args)
    {
        int? maybeInt = 42;
        string? maybeStr = "hello";
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"maybeInt={(object?)maybeInt ?? "Void"}"));
        global::System.Console.WriteLine($"maybeStr={(object?)maybeStr ?? "Void"}");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
