using global::Standard;

namespace Snippet;

public class Program
{
    public static void Main(string[] args)
    {
        int code = 99;
        string meaning = code switch { 0 => "Zero", 1 => "One", var _ => "Other" };
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"Code {code} => {meaning}"));
        int code2 = 50;
        string meaning2 = code2 switch { 0 => "Zero", 1 => "One", var _ => "Other" };
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"Code {code2} => {meaning2}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
