using global::Standard;

namespace Snippet;

public class Program
{
    public static void Main(string[] args)
    {
        int[] numbers = new int[] { 10, 20, 30, 40, 50 };
        {
            if (numbers is [var first, .. var middle, var last])
            {
                global::System.Console.WriteLine(global::System.FormattableString.Invariant($"first={first}"));
                global::System.Console.WriteLine(global::System.FormattableString.Invariant($"last={last}"));
                global::System.Console.WriteLine(global::System.FormattableString.Invariant($"middleLength={middle.Length}"));
                global::System.Console.WriteLine(global::System.FormattableString.Invariant($"middleFirst={middle[0]}"));
            }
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
