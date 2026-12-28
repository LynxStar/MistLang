#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        System.IO.FileAttributes now = (System.IO.FileAttributes.ReadOnly | System.IO.FileAttributes.Hidden);
        System.IO.FileAttributes before = now;
        now = (now & (~System.IO.FileAttributes.Hidden));
        now = (now | System.IO.FileAttributes.System);
        Console.WriteLine(("now: " + MistText.Format(now)));
        Console.WriteLine(("before: " + MistText.Format(before)));
        System.IO.EnumerationOptions options = new System.IO.EnumerationOptions();
        Console.WriteLine(("skipped: " + MistText.Format(options.AttributesToSkip)));
        System.IO.EnumerationOptions t17 = options;
        System.IO.FileAttributes t21 = (t17.AttributesToSkip & (~System.IO.FileAttributes.Hidden));
        t17.AttributesToSkip = t21;
        Console.WriteLine(("skipped: " + MistText.Format(options.AttributesToSkip)));
    }
}
