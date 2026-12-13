using global::Standard;

namespace Snippet;

public class Program
{
    public static void Main(string[] args)
    {
        object u = 42;
        global::System.Console.WriteLine(global::MistInvariant.Text(u));
        u = "hello";
        global::System.Console.WriteLine(global::MistInvariant.Text(u));
        u = true;
        global::System.Console.WriteLine(global::MistInvariant.Text(u));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
