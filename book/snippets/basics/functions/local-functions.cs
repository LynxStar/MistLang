using global::Standard;

namespace Snippet;

public class Program
{
    public static void Main()
    {
        global::System.Console.WriteLine(Describe(3));
        string Describe(int n)
        {
            if (IsEven(n))
            {
                return global::System.FormattableString.Invariant($"{n} is even");
            }
            return global::System.FormattableString.Invariant($"{n} is odd");
        }
        bool IsEven(int n)
        {
            return n % 2 == 0;
        }
        int calls = 0;
        void Count()
        {
            calls = calls + 1;
        }
        Count();
        Count();
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"calls={calls}"));
        static int Square(int x)
        {
            return x * x;
        }
        global::System.Console.WriteLine(Square(7).ToString(global::System.Globalization.CultureInfo.InvariantCulture));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
