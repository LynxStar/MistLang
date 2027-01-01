#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        int[] t1 = new int[5];
        t1[0] = 10;
        t1[1] = 20;
        t1[2] = 30;
        t1[3] = 40;
        t1[4] = 50;
        int[] numbers = t1;
        int first = default(int);
        int[] middle = default(int[]);
        int last = default(int);
        {
            int[] t2 = numbers;
            bool t5;
            if ((t2.Length >= 2))
            {
                first = t2[0];
                System.Range t9 = new System.Range(new System.Index(1, false), new System.Index(1, true));
                middle = t2[t9];
                System.Index t11 = new System.Index(1, true);
                last = t2[t11];
                t5 = true;
            }
            else
            {
                t5 = false;
            }
            if (t5)
            {
                Console.WriteLine(("first=" + MistText.Format(first)));
                Console.WriteLine(("last=" + MistText.Format(last)));
                Console.WriteLine(("middleLength=" + MistText.Format(middle.Length)));
                Console.WriteLine(("middleFirst=" + MistText.Format(middle[0])));
            }
        }
    }
}
