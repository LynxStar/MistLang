#nullable enable annotations
using Console = System.Console;
namespace OperatorExample;
public class Program
{
    private static int Low(int value)
    {
        return (value & 7);
    }
    private static int Pick(int bits, int n)
    {
        return (bits >> (n & 31));
    }
    public static void Main()
    {
        int flags = 5;
        int mask = 2;
        byte b = unchecked((byte)15);
        byte low = ((byte)(b & 15));
        byte t2 = b;
        byte t3 = unchecked((byte)(~4));
        b = ((byte)(t2 & t3));
        b = ((byte)(b | 128));
        b = ((byte)(b ^ 1));
        b = ((byte)(b << 1));
        b = ((byte)(b >> 2));
        string t13 = MistText.Format(low);
        string t14 = MistText.Format(b);
        Console.WriteLine(((("mask=" + t13) + ", changed=") + t14));
        string t20 = MistText.Format((flags & 1));
        string t23 = MistText.Format((flags | 2));
        string t28 = MistText.Format(((flags | mask) ^ 3));
        string t30 = MistText.Format((~flags));
        Console.WriteLine(((((((("and=" + t20) + ", or=") + t23) + ", xor=") + t28) + ", not=") + t30));
        int t38 = (1 << 3);
        string t39 = MistText.Format(t38);
        string t42 = MistText.Format(Program.Low(flags));
        string t44 = MistText.Format(Program.Pick(128, 35));
        Console.WriteLine(((((("shift=" + t39) + ", bounded=") + t42) + ", picked=") + t44));
        string t53 = MistText.Format(((flags & 1) == 1));
        string t56 = MistText.Format(((int)Mode.Execute));
        Console.WriteLine(((("comparison=" + t53) + ", enum=") + t56));
        int t60 = flags;
        Console.WriteLine(MistText.Format(((object)((t60 == 5) && (!(t60 == 6))))));
        Console.WriteLine(((flags == 5) ? "five" : "other"));
        bool truth = true;
        bool t69 = truth;
        Console.WriteLine(((t69 == true) ? "yes" : ((t69 == false) ? "no" : "future")));
    }
}

#nullable enable annotations
namespace OperatorExample;
public enum Mode : int
{
    Execute = 8,
}
