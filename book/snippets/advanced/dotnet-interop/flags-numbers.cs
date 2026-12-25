using Standard;
using System.IO;

namespace Snippet;

public class Program
{
    public static void Main(string[] args)
    {
        FileAttributes found = unchecked((FileAttributes)(((FileAttributes)(FileAttributes.ReadOnly)) | ((FileAttributes)(FileAttributes.Hidden))));
        int stored = ((int)found);
        FileAttributes loaded = ((FileAttributes?)(stored)) ?? default(FileAttributes);
        System.Console.WriteLine(System.FormattableString.Invariant($"{stored}: {loaded}"));
        FileAttributes unnamed = ((FileAttributes?)(1073741824)) ?? default(FileAttributes);
        unnamed |= FileAttributes.Hidden;
        System.Console.WriteLine($"{unnamed}");
        foreach (FileAttributes one in ((unnamed) switch { var __e1 => System.Array.FindAll(new FileAttributes[] { (FileAttributes)(1), (FileAttributes)(2), (FileAttributes)(4), (FileAttributes)(16), (FileAttributes)(32), (FileAttributes)(64), (FileAttributes)(128), (FileAttributes)(256), (FileAttributes)(512), (FileAttributes)(1024), (FileAttributes)(2048), (FileAttributes)(4096), (FileAttributes)(8192), (FileAttributes)(16384), (FileAttributes)(32768), (FileAttributes)(131072) }, __e2 => (__e1 & __e2) != 0) }))
        {
            System.Console.WriteLine($"visited {one}");
        }
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
