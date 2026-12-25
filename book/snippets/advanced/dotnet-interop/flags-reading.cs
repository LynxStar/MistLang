using Standard;
using System.IO;

namespace Snippet;

public class Program
{
    public static string Describe(FileAccess access)
    {
        return access switch { var __e1 when ((__e1) & FileAccess.Read) == FileAccess.Read => "read only", var _ when new bool?(true).GetValueOrDefault() && (((access) & FileAccess.Write) == FileAccess.Write) => "can write", var _ => "something else" };
    }

    public static void Main(string[] args)
    {
        FileAccess access = FileAccess.Read;
        System.Console.WriteLine($"Read: {(((access) & FileAccess.Read) == FileAccess.Read)}");
        System.Console.WriteLine($"ReadWrite: {(((access) & FileAccess.ReadWrite) == FileAccess.ReadWrite)}");
        FileAccess both = unchecked((FileAccess)(((FileAccess)(FileAccess.Read)) | ((FileAccess)(FileAccess.Write))));
        System.Console.WriteLine($"on: {(((both) & FileAccess.Read) == FileAccess.Read)}");
        System.Console.WriteLine($"is: {(((both) & FileAccess.Read) == FileAccess.Read)}");
        System.Console.WriteLine(Describe(access));
        System.Console.WriteLine(Describe(both));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
