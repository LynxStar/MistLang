#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Pair p = Factory.Create();
        string t2 = MistText.Format(p.X);
        string t4 = MistText.Format(p.Y);
        Console.WriteLine(((("X=" + t2) + " Y=") + t4));
    }
}

#nullable enable annotations
namespace Snippet;
public class Pair
{
    public int X;
    public int Y;
}

#nullable enable annotations
namespace Snippet;
public class Factory
{
    public static Pair Create()
    {
        return new Pair();
    }
}
