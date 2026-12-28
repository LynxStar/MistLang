#nullable enable annotations
using Console = System.Console;
namespace WindowExample;
public class Program
{
    public static void PrintRange(int low, int high)
    {
        string t1 = MistText.Format(low);
        string t2 = MistText.Format(high);
        Console.WriteLine(((t1 + " to ") + t2));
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
        Program.PrintRange(low, high);
    }
    public static void Fill(System.Span<int> items, int n)
    {
        int i = 0;
        while ((i < n))
        {
            {
                System.Span<int> t4 = items;
                t4[i] = i;
            }
            i = (i + 1);
        }
    }
    public static void Main()
    {
        Program.Pick(true);
        Program.Pick(false);
        System.Span<int> t1 = stackalloc int[4];
        System.Span<int> items = t1;
        System.Span<int> t2 = items;
        int t3 = ((int)4);
        Program.Fill(t2, t3);
        System.Span<int> t4 = items;
        Console.WriteLine(MistText.Format(((object)t4[3])));
    }
}
