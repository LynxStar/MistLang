using Standard;

namespace Snippet;

public class Program
{
    public static void Main(string[] args)
    {
        UserId first = ((UserId)(41));
        UserId next = first + ((UserId)(1));
        int raw = next;
        object boxed = next;
        System.Console.WriteLine(System.FormattableString.Invariant($"next={next} value={next.Value} even={next.IsEven()} raw={raw}"));
        System.Console.WriteLine($"is UserId={boxed is UserId} is int={boxed is int}");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
