#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Needs(int low, int high)
    {
        string t1 = MistText.Format(low);
        string t2 = MistText.Format(high);
        Console.WriteLine(((t1 + " < ") + t2));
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
        Program.Needs(low, high);
    }
    public static void Main(string[] args)
    {
        Program.Pick(true);
        Program.Pick(false);
    }
}
