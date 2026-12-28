#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        int[] t1 = new int[3];
        t1[0] = 10;
        t1[1] = 20;
        t1[2] = 30;
        int[] numbers = t1;
        int third = default(int);
        {
            int[] t2 = numbers;
            bool t5;
            if ((t2.Length == 3))
            {
                bool t8;
                if ((t2[0] > 0))
                {
                    third = t2[2];
                    t8 = true;
                }
                else
                {
                    t8 = false;
                }
                t5 = t8;
            }
            else
            {
                t5 = false;
            }
            if (t5)
            {
                Console.WriteLine(("third=" + MistText.Format(third)));
            }
        }
    }
}
