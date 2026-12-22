using Standard;
using System.IO;

namespace Snippet;

public class Program
{
    public static void Main(string[] args)
    {
        FileAccess access = (FileAccess.ReadWrite);
        foreach (FileAccess one in ((access) switch { var __e1 => System.Array.FindAll(new FileAccess[] { (FileAccess)(1), (FileAccess)(2) }, __e2 => (__e1 & __e2) != 0) }))
        {
            System.Console.WriteLine($"{one}");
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
