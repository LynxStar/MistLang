using Standard;

namespace Variadic;

public class Program
{
    public static void Main()
    {
        Row_2<string, int> seat = new Row_2<string, int>(("A", 7));
        string code = seat.Map<string>((string r, int n) => System.FormattableString.Invariant($"{r}{n}"));
        Row_3<int, int, int> rgb = new Row_3<int, int, int>((2, 3, 4));
        int sum = rgb.Map<int>((int r, int g, int b) => r + g + b);
        System.Console.WriteLine(code);
        System.Console.WriteLine(sum.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
