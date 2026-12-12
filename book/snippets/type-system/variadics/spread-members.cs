using global::Standard;

namespace Snippet;

public class Program
{
    public static void Main(string[] cmdArgs)
    {
        global::Snippet.Bundle_3<int, string, bool> bundle = new global::Snippet.Bundle_3<int, string, bool>((42, "hi", true));
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"agg={bundle.Item.Item1}:{bundle.Item.Item2}:{bundle.Item.Item3}"));
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"item1={bundle.Item1}"));
        global::System.Func<int, string, bool, string> fmt = (int a, string b, bool c) => global::System.FormattableString.Invariant($"{a}-{b}-{c}");
        string mapped = bundle.Map<string>(fmt);
        global::System.Console.WriteLine($"map={mapped}");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
