using Standard;
using System.IO;

namespace Snippet;

public class Program
{
    public static string Describe(FileAccess access)
    {
        return $"access {access}";
    }

    public static void Main(string[] args)
    {
        FileAttributes both = (FileAttributes.ReadOnly | FileAttributes.Hidden);
        FileAttributes more = (both | FileAttributes.System);
        FileAttributes none = (FileAttributes)0;
        System.Console.WriteLine($"{both}");
        System.Console.WriteLine($"{more}");
        System.Console.WriteLine($"{none == (FileAttributes)0}");
        System.Console.WriteLine(Describe((FileAccess.Read | FileAccess.Write)));
        FileAccess typed = ((FileAccess)((FileAccess.Read)));
        FileAccess[] array = new FileAccess[] { FileAccess.Read, FileAccess.Write };
        System.Console.WriteLine(System.FormattableString.Invariant($"{typed}, {array.Length} elements"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
