#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Below(int i, int n)
    {
        string t1 = MistText.Format(i);
        string t2 = MistText.Format(n);
        Console.WriteLine(((t1 + " < ") + t2));
    }
    public static void Ordered(double left, double right)
    {
        string t1 = MistText.Format(left);
        string t2 = MistText.Format(right);
        Console.WriteLine(((t1 + " < ") + t2));
    }
    public static void Select(int i, int n)
    {
        bool ok = (i < n);
        if (ok)
        {
            Program.Below(i, n);
        }
    }
    public static void Compare(double left, double right)
    {
        if ((left < right))
        {
            Program.Ordered(left, right);
        }
    }
    public static void Main(string[] args)
    {
        Program.Select(2, 5);
        double t1 = unchecked(-(2D));
        Program.Compare(t1, 3D);
    }
}
