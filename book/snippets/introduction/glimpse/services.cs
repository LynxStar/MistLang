#nullable enable annotations
using Console = System.Console;
namespace Services;
public class Program
{
    public static string Describe(Union_Int32_String service)
    {
        int port = default(int);
        string name = default(string);
        Union_Int32_String t1 = service;
        string t2;
        bool t4;
        if ((t1.Payload is int))
        {
            int t5 = ((int)t1.Payload);
            int t6 = ((int)0);
            bool t8;
            if ((t5 > t6))
            {
                int t9 = ((int)65535);
                t8 = (t5 <= t9);
            }
            else
            {
                t8 = false;
            }
            bool t11;
            if (t8)
            {
                port = t5;
                t11 = true;
            }
            else
            {
                t11 = false;
            }
            t4 = t11;
        }
        else
        {
            t4 = false;
        }
        if (t4)
        {
            t2 = ("Port " + MistText.Format(port));
        }
        else
        {
            bool t15;
            if ((t1.Payload is string))
            {
                string t16 = ((string)t1.Payload);
                bool t18;
                if (MistRegexPatterns.Match_pattern0(t16))
                {
                    name = t16;
                    t18 = true;
                }
                else
                {
                    t18 = false;
                }
                t15 = t18;
            }
            else
            {
                t15 = false;
            }
            if (t15)
            {
                t2 = name;
            }
            else
            {
                throw new System.Diagnostics.UnreachableException();
            }
        }
        return t2;
    }
    public static void Main()
    {
        int t1 = 443;
        Console.WriteLine(Program.Describe(new Union_Int32_String("Standard.Int32", ((object)t1))));
        string t4 = "https";
        Console.WriteLine(Program.Describe(new Union_Int32_String("Standard.String", ((object)t4))));
    }
}
