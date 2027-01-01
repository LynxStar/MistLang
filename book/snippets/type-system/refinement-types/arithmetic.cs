#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Compute(int a)
    {
        int sum = (a + 5);
        int diff = (a - 2);
        int negated = (-a);
        bool yes = true;
        bool opposite = (!yes);
        Console.WriteLine(MistText.Format(((object)negated)));
        Console.WriteLine(MistText.Format(((object)opposite)));
        int computed = (a + 10);
        int verified = default(int);
        {
            int t6 = computed;
            bool t8;
            if ((t6 >= 18))
            {
                verified = t6;
                t8 = true;
            }
            else
            {
                t8 = false;
            }
            if (t8)
            {
                Console.WriteLine(("Still adult: " + MistText.Format(verified)));
            }
        }
    }
    public static void Main(string[] args)
    {
        int t1 = ((int)20);
        Program.Compute(t1);
    }
}
