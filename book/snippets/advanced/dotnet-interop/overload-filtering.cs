using global::Standard;
using global::System.Text;

namespace Snippet;

public class Program
{
    public static void Main(string[] args)
    {
        byte[] bytes = global::System.Text.Encoding.UTF8.GetBytes("Hello");
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"length={bytes.Length}"));
        string text = global::System.Text.Encoding.UTF8.GetString(bytes);
        global::System.Console.WriteLine($"text={text}");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
