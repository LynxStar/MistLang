using global::Standard;

namespace Snippet;

public class Program
{
    public static void Compute(int a)
    {
        int sum = a + 5;
        int diff = a - 2;
        int negated = -a;
        bool yes = true;
        bool opposite = !yes;
        global::System.Console.WriteLine(negated.ToString(global::System.Globalization.CultureInfo.InvariantCulture));
        global::System.Console.WriteLine(opposite);
        int computed = a + 10;
        {
            if (computed is int and >= 18 and var verified)
            {
                global::System.Console.WriteLine(global::System.FormattableString.Invariant($"Still adult: {verified}"));
            }
        }
    }

    public static void Main(string[] args)
    {
        Compute(20);
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
