#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Union_Int32_String mixed = new Union_Int32_String("Standard.Int32", ((object)123));
        int n = default(int);
        string s = default(string);
        Union_Int32_String t1 = mixed;
        string t2;
        bool t3 = (t1.Payload is int);
        if (t3)
        {
            n = ((int)t1.Payload);
            t2 = ("integer: " + MistText.Format(n));
        }
        else
        {
            bool t7 = (t1.Payload is string);
            if (t7)
            {
                s = ((string)t1.Payload);
                t2 = ("string: " + s);
            }
            else
            {
                throw new System.Diagnostics.UnreachableException();
            }
        }
        string result = t2;
        Console.WriteLine(result);
        Union_Int32_String mixed2 = new Union_Int32_String("Standard.String", ((object)"hello"));
        int n_1 = default(int);
        string s_1 = default(string);
        Union_Int32_String t12 = mixed2;
        string t13;
        bool t14 = (t12.Payload is int);
        if (t14)
        {
            n_1 = ((int)t12.Payload);
            t13 = ("integer: " + MistText.Format(n_1));
        }
        else
        {
            bool t18 = (t12.Payload is string);
            if (t18)
            {
                s_1 = ((string)t12.Payload);
                t13 = ("string: " + s_1);
            }
            else
            {
                throw new System.Diagnostics.UnreachableException();
            }
        }
        string result2 = t13;
        Console.WriteLine(result2);
    }
}
