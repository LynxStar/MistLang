using global::Standard;

namespace Snippet;

public class MathUtils
{
    public static int Add(int a, int b)
    {
        return a + b;
    }

    public static string Greet(string name)
    {
        return $"Hello, {name}!";
    }

    public static void Main(string[] args)
    {
        int result = Add(3, 4);
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"Add(3, 4) = {result}"));
        global::System.Console.WriteLine(Greet("Mist"));
    }

    public MathUtils()
    {
    }

    public static MathUtils __CreateDefault()
    {
        return new MathUtils();
    }
}
