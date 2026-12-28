#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static int Same(int value)
    {
        return value;
    }
    public static string Pick(Union_Int32_String value)
    {
        int left = default(int);
        {
            Union_Int32_String t1 = value;
            bool t2 = (t1.Payload is int);
            if (t2)
            {
                left = ((int)t1.Payload);
                return ("T " + MistText.Format(left));
            }
        }
        return "R";
    }
    public static int Apply(System.Func<int, int> f, int value)
    {
        return f(value);
    }
    public static void Main(string[] args)
    {
        System.Func<int, int> same = (int value) =>
        {
            return Program.Same(value);
        };
        System.Func<Union_Int32_String, string> pick = (Union_Int32_String value) =>
        {
            return Program.Pick(value);
        };
        string t5 = MistText.Format(same(7));
        string t8 = pick(new Union_Int32_String("Standard.Int32", ((object)5)));
        string t11 = pick(new Union_Int32_String("Standard.String", ((object)"w")));
        System.Func<int, int> t13 = (int value) =>
        {
            return Program.Same(value);
        };
        string t15 = MistText.Format(Program.Apply(t13, 3));
        Console.WriteLine(((((((("same(7)=" + t5) + " pick(5)=") + t8) + " pick(w)=") + t11) + " applied=") + t15));
    }
}
