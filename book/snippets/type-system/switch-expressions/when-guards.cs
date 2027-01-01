#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        int number = unchecked(-(5));
        int n = default(int);
        int n_1 = default(int);
        int t1 = number;
        string t2;
        n = t1;
        if ((n > 0))
        {
            t2 = "positive";
        }
        else
        {
            n_1 = t1;
            t2 = ((n_1 < 0) ? "negative" : "zero");
        }
        string sign = t2;
        string t7 = MistText.Format(number);
        string t8 = sign;
        Console.WriteLine(((("Number " + t7) + " => ") + t8));
        int amount = 150;
        int n_2 = default(int);
        int n_3 = default(int);
        int t12 = amount;
        string t13;
        n_2 = t12;
        if ((n_2 >= 100))
        {
            t13 = (("premium (value=" + MistText.Format(n_2)) + ")");
        }
        else
        {
            n_3 = t12;
            t13 = ((n_3 >= 50) ? (("standard (value=" + MistText.Format(n_3)) + ")") : "basic");
        }
        string tier = t13;
        string t24 = MistText.Format(amount);
        string t25 = tier;
        Console.WriteLine(((("Amount " + t24) + " => ") + t25));
    }
}
