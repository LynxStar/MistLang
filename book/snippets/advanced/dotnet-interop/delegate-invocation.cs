using global::Standard;

namespace Snippet;

public class Program
{
    public static void Main()
    {
        global::System.Predicate<int> isEven = new global::System.Predicate<int>((int x) => x % 2 == 0);
        bool result = isEven(4);
        global::System.Console.WriteLine(result);
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
