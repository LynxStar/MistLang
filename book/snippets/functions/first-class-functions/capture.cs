using global::Standard;

namespace Snippet;

public class Program
{
    public static void Main(string[] args)
    {
        int counter = 0;
        global::System.Func<int> increment = () =>
        {
            counter = counter + 1;
            return counter;
        }
;
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"increment()={increment()}"));
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"increment()={increment()}"));
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"counter={counter}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
