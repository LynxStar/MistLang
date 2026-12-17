using Standard;

namespace WindowExample;

public class Program
{
    public static void PrintRange(int low, int high)
    {
        System.Console.WriteLine(System.FormattableString.Invariant($"{low} to {high}"));
    }

    public static void Pick(bool small)
    {
        int low;
        int high;
        if (small)
        {
            low = 1;
            high = 2;
        }
        else
        {
            low = 100;
            high = 200;
        }
        PrintRange(low, high);
    }

    public static void Fill(System.Span<int> items, int n)
    {
        for (int i = 0; i < n; i++)
        {
            items[i] = i;
        }
    }

    public static void Main()
    {
        Pick(true);
        Pick(false);
        System.Span<int> items = stackalloc int[4];
        Fill(items, 4);
        System.Console.WriteLine(items[3].ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
