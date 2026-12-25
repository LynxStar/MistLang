using Standard;

namespace Predicates;

public class Program
{
    public static void Main()
    {
        int port = 443;
        int offset = -1;
        int outside = 101;
        decimal price = 0.99m;
        float gain = 1.5f;
        bool flag = true;
        double ratio = 0.5;
        char digit = '7';
        System.Console.WriteLine(System.FormattableString.Invariant($"{port} {offset} {outside} {flag}"));
        System.Console.WriteLine(System.FormattableString.Invariant($"{ratio} {price} {gain} {digit}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
