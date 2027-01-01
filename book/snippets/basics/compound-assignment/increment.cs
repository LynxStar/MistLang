#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        int i = 5;
        int t1 = i;
        i = (t1 + 1);
        int before = t1;
        int t4 = (i + 1);
        i = t4;
        int after = t4;
        string t5 = MistText.Format(before);
        string t6 = MistText.Format(after);
        string t7 = MistText.Format(i);
        Console.WriteLine(((((("i++ gave " + t5) + ", ++i gave ") + t6) + ", i is ") + t7));
        System.Collections.Generic.List<int> queue = new System.Collections.Generic.List<int>();
        queue.Add(10);
        queue.Add(20);
        int k = 0;
        if ((queue.Count > 1))
        {
            System.Collections.Generic.List<int> t17 = queue;
            int t18 = k;
            k = (t18 + 1);
            int read = t17[t18];
            string t21 = MistText.Format(read);
            string t22 = MistText.Format(k);
            Console.WriteLine(((("queue[k++] read " + t21) + ", k is ") + t22));
        }
        int countdown = 3;
        while (true)
        {
            int t26 = countdown;
            countdown = (t26 - 1);
            if ((t26 > 0))
            {
            }
            else
            {
                break;
            }
            Console.WriteLine(("tick " + MistText.Format(countdown)));
        }
        double half = 0.5D;
        double t31 = half;
        double t32 = ((double)1);
        half = (t31 + t32);
        Console.WriteLine(("half is " + MistText.Format(half)));
    }
}
