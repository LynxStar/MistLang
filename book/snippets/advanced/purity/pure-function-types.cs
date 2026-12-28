#nullable enable annotations
using Console = System.Console;
namespace PurityFunctions;
public class Program
{
    public static int Twice(System.Func<int, int> f, int x)
    {
        return f(f(x));
    }
    public static int AddTen(int n)
    {
        return (n + 10);
    }
    public static void Main(string[] args)
    {
        System.Func<int, int> t3 = (int n) =>
        {
            return (n + 1);
        };
        Console.WriteLine(("Twice(n => n + 1, 3)=" + MistText.Format(Program.Twice(t3, 3))));
        System.Func<int, int> t8 = (int n) =>
        {
            return Program.AddTen(n);
        };
        Console.WriteLine(("Twice(AddTen, 1)=" + MistText.Format(Program.Twice(t8, 1))));
        int offset = 100;
        System.Func<int, int> shift = (int n) =>
        {
            return (n + offset);
        };
        Console.WriteLine(("Twice(shift, 1)=" + MistText.Format(Program.Twice(shift, 1))));
        System.Func<int, int> plain = shift;
        Console.WriteLine(("plain(1)=" + MistText.Format(plain(1))));
    }
}
