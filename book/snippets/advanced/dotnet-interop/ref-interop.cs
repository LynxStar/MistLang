#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        int value = 42;
        int old = System.Threading.Interlocked.Exchange(ref value, 100);
        string t1 = MistText.Format(old);
        string t2 = MistText.Format(value);
        Console.WriteLine(((("old=" + t1) + ", new=") + t2));
    }
}
