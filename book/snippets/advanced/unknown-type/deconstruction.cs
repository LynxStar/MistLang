using global::Standard;

namespace Snippet;

public class Program
{
    public static void Main(string[] args)
    {
        (int, object) source = (7, "seven");
        (int num, object data) = source;
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"num={num}"));
        {
            if (data is string ds)
            {
                global::System.Console.WriteLine($"data narrowed to string: {ds}");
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
