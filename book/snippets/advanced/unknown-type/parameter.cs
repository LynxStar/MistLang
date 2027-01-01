#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    private static void Describe(object value)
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
    }
    public static void Main(string[] args)
    {
        object t1 = ((object)42);
        Program.Describe(t1);
        object t2 = ((object)"mist");
        Program.Describe(t2);
    }
}
