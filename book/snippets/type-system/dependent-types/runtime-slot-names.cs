#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Written(int n, string[] source)
    {
        int size = (n + 1);
        int t2 = size;
        System.Func<int, string> t3 = (int k) =>
        {
            return "x";
        };
        string[] t4 = new string[t2];
        int index = 0;
        while ((index < t2))
        {
            string t6 = t3(index);
            t4[index] = t6;
            index = (index + 1);
        }
        string[] a = t4;
        Console.WriteLine(("a: length " + MistText.Format(a.Length)));
        int t11 = source.Length;
        System.Func<int, string> t12 = (int k) =>
        {
            return "y";
        };
        string[] t13 = new string[t11];
        int index_1 = 0;
        while ((index_1 < t11))
        {
            string t15 = t12(index_1);
            t13[index_1] = t15;
            index_1 = (index_1 + 1);
        }
        string[] b = t13;
        Console.WriteLine(("b: length " + MistText.Format(b.Length)));
    }
    public static void Main()
    {
        int t1 = ((int)15);
        string[] t2 = new string[2];
        t2[0] = "p";
        t2[1] = "q";
        Program.Written(t1, t2);
    }
}
