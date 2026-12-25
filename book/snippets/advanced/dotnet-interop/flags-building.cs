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
        FileAttributes both = unchecked((FileAttributes)(((FileAttributes)(FileAttributes.ReadOnly)) | ((FileAttributes)(FileAttributes.Hidden))));
        FileAttributes more = unchecked((FileAttributes)(((FileAttributes)(both)) | ((FileAttributes)(FileAttributes.System))));
        FileAttributes none = default(FileAttributes);
        System.Console.WriteLine($"{both}");
        System.Console.WriteLine($"{more}");
        System.Console.WriteLine($"{none == default(FileAttributes)}");
        System.Console.WriteLine(Describe(unchecked((FileAccess)(((FileAccess)(FileAccess.Read)) | ((FileAccess)(FileAccess.Write))))));
        FileAccess typed = FileAccess.Read;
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
