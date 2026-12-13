using global::Standard;
using global::System.IO;

namespace Snippet;

public class Program
{
    public static void Main(string[] args)
    {
        global::System.IO.MemoryStream memory = new global::System.IO.MemoryStream();
        memory.WriteByte(65);
        memory.WriteByte(66);
        global::System.IO.Stream stream = memory;
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"length={stream.Length}"));
        global::System.Console.WriteLine($"canRead={stream.CanRead}");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
