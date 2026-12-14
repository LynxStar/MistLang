using global::Standard;

namespace Snippet;

public class Program
{
    public static void Main(string[] args)
    {
        string outer = "visible everywhere";
        {
            string inner = "only visible in this block";
            global::System.Console.WriteLine(inner);
            global::System.Console.WriteLine(outer);
        }
        global::System.Console.WriteLine(outer);
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
