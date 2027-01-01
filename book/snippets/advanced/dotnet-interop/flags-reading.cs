#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static string Describe(System.IO.FileAccess access)
    {
        System.IO.FileAccess t1 = access;
        string t2;
        System.IO.FileAccess t3 = System.IO.FileAccess.Read;
        if (object.Equals((t1 & t3), t3))
        {
            t2 = "read only";
        }
        else
        {
            System.IO.FileAccess t6 = access;
            System.IO.FileAccess t7 = System.IO.FileAccess.Write;
            t2 = (object.Equals((t6 & t7), t7) ? "can write" : "something else");
        }
        return t2;
    }
    public static void Main(string[] args)
    {
        System.IO.FileAccess access = System.IO.FileAccess.Read;
        System.IO.FileAccess t1 = access;
        System.IO.FileAccess t2 = System.IO.FileAccess.Read;
        Console.WriteLine(("Read: " + MistText.Format(object.Equals((t1 & t2), t2))));
        System.IO.FileAccess t7 = access;
        System.IO.FileAccess t8 = System.IO.FileAccess.ReadWrite;
        Console.WriteLine(("ReadWrite: " + MistText.Format(object.Equals((t7 & t8), t8))));
        System.IO.FileAccess both = (System.IO.FileAccess.Read | System.IO.FileAccess.Write);
        System.IO.FileAccess t15 = both;
        System.IO.FileAccess t16 = System.IO.FileAccess.Read;
        Console.WriteLine(("on: " + MistText.Format(object.Equals((t15 & t16), t16))));
        System.IO.FileAccess t21 = both;
        System.IO.FileAccess t22 = System.IO.FileAccess.Read;
        Console.WriteLine(("is: " + MistText.Format(object.Equals((t21 & t22), t22))));
        Console.WriteLine(Program.Describe(access));
        Console.WriteLine(Program.Describe(both));
    }
}
