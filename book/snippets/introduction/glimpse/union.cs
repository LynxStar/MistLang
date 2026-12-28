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
        bool t3 = (t1.Payload is int);
        if (t3)
        {
            port = ((int)t1.Payload);
            t2 = ("Port " + MistText.Format(port));
        }
        else
        {
            bool t7 = (t1.Payload is string);
            if (t7)
            {
                name = ((string)t1.Payload);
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
        Console.WriteLine(Program.Describe(new Union_Int32_String("Standard.Int32", ((object)443))));
        Console.WriteLine(Program.Describe(new Union_Int32_String("Standard.String", ((object)"https"))));
    }
}
