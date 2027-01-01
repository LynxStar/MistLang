#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Describe(object value)
    {
        int i = default(int);
        {
            object t1 = value;
            bool t2 = (((object)t1) is int);
            if (t2)
            {
                i = ((int)((object)t1));
                Console.WriteLine(("int: " + MistText.Format(i)));
            }
        }
        string s = default(string);
        {
            object t6 = value;
            bool t7 = (((object)t6) is string);
            if (t7)
            {
                s = ((string)((object)t6));
                Console.WriteLine(("string: " + s));
            }
        }
        bool b = default(bool);
        {
            object t11 = value;
            bool t12 = (((object)t11) is bool);
            if (t12)
            {
                b = ((bool)((object)t11));
                Console.WriteLine(("bool: " + MistText.Format(b)));
            }
        }
    }
    public static void Main()
    {
        object t1 = ((object)7);
        Program.Describe(t1);
        object t2 = ((object)"ready");
        Program.Describe(t2);
        object t3 = ((object)true);
        Program.Describe(t3);
    }
}
