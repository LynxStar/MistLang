using global::Standard;

namespace Snippet;

public class Program
{
    public static void Main(string[] args)
    {
        byte level = 250;
        byte step = 10;
        level += step;
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"level is {level}"));
        byte top = 255;
        top++;
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"top is {top}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
