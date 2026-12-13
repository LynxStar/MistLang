using global::Standard;
using global::System.Threading;

namespace Snippet;

public class Program
{
    public static void Main(string[] args)
    {
        int value = 42;
        int old = global::System.Threading.Interlocked.Exchange(ref value, 100);
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"old={old}, new={value}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
