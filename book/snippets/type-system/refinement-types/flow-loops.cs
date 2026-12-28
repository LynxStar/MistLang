#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Fill(System.Span<int> items, int n)
    {
        int total = 0;
        {
            int i = 0;
            while ((i < n))
            {
                {
                    System.Span<int> t4 = items;
                    t4[i] = i;
                    total = (total + i);
                }
                i = (i + 1);
            }
        }
        string t10 = MistText.Format(n);
        string t11 = MistText.Format(total);
        Console.WriteLine(((("Filled " + t10) + ", total ") + t11));
    }
    public static void Main(string[] args)
    {
        System.Span<int> t1 = stackalloc int[4];
        System.Span<int> items = t1;
        System.Span<int> t2 = items;
        int t3 = ((int)4);
        Program.Fill(t2, t3);
    }
}
