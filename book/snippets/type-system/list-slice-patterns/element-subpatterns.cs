using global::Standard;

namespace Snippet;

public class Program
{
    public static void Main(string[] args)
    {
        int[] numbers = new int[] { 10, 20, 30 };
        {
            if (numbers is [> 0, var _, var third])
            {
                global::System.Console.WriteLine(global::System.FormattableString.Invariant($"third={third}"));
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
