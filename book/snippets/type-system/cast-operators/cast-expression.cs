using global::Standard;

namespace Snippet;

public class Program
{
    public static void Main(string[] args)
    {
        global::Snippet.Celsius body = new global::Snippet.Celsius(37.0);
        global::Snippet.Kelvin bodyK = ((global::Snippet.Kelvin)(body));
        global::System.Console.WriteLine(bodyK.Describe());
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
