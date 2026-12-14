using global::Standard;

namespace Snippet;

public class Program
{
    public static void Main(string[] args)
    {
        global::Snippet.UserId first = ((global::Snippet.UserId)(41));
        global::Snippet.UserId next = first + ((global::Snippet.UserId)(1));
        int raw = next;
        object boxed = next;
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"next={next} value={next.Value} even={next.IsEven()} raw={raw}"));
        global::System.Console.WriteLine($"is UserId={(boxed is global::Snippet.UserId)} is int={boxed is int}");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
