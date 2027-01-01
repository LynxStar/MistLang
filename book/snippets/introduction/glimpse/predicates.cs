#nullable enable annotations
using Console = System.Console;
namespace Predicates;
public class Program
{
    public static void Main()
    {
        int port = ((int)443);
        int t1 = unchecked(-(1));
        int offset = ((int)t1);
        int outside = ((int)101);
        decimal price = 0.99M;
        float gain = 1.5F;
        bool flag = true;
        double ratio = 0.5D;
        char digit = ((char)'7');
        string t2 = MistText.Format(port);
        string t3 = MistText.Format(offset);
        string t4 = MistText.Format(outside);
        string t5 = MistText.Format(flag);
        Console.WriteLine(((((((t2 + " ") + t3) + " ") + t4) + " ") + t5));
        string t12 = MistText.Format(ratio);
        string t13 = MistText.Format(price);
        string t14 = MistText.Format(gain);
        string t15 = MistText.Format(digit);
        Console.WriteLine(((((((t12 + " ") + t13) + " ") + t14) + " ") + t15));
    }
}
