#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static string Describe(System.IO.FileAccess access)
    {
        return ("access " + MistText.Format(access));
    }
    public static void Main(string[] args)
    {
        System.IO.FileAttributes both = (System.IO.FileAttributes.ReadOnly | System.IO.FileAttributes.Hidden);
        System.IO.FileAttributes more = (both | System.IO.FileAttributes.System);
        System.IO.FileAttributes none = default(System.IO.FileAttributes);
        Console.WriteLine(MistText.Format(both));
        Console.WriteLine(MistText.Format(more));
        System.IO.FileAttributes t8 = default(System.IO.FileAttributes);
        Console.WriteLine(MistText.Format(object.Equals(none, t8)));
        Console.WriteLine(Program.Describe((System.IO.FileAccess.Read | System.IO.FileAccess.Write)));
        System.IO.FileAccess typed = System.IO.FileAccess.Read;
        System.IO.FileAccess[] t15 = new System.IO.FileAccess[2];
        System.IO.FileAccess t16 = System.IO.FileAccess.Read;
        t15[0] = t16;
        System.IO.FileAccess t17 = System.IO.FileAccess.Write;
        t15[1] = t17;
        System.IO.FileAccess[] array = t15;
        string t18 = MistText.Format(typed);
        string t20 = MistText.Format(array.Length);
        Console.WriteLine((((t18 + ", ") + t20) + " elements"));
    }
}
