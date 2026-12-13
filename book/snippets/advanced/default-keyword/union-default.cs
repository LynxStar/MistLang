using global::Standard;

namespace Snippet;

public class Program
{
    public static void Main(string[] args)
    {
        int? maybeInt = null;
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"maybeInt={(object?)maybeInt ?? "Void"}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
