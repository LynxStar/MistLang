#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static int Pick(int first, int second, bool takeFirst)
    {
        if (takeFirst)
        {
            return first;
        }
        return second;
    }
    public static int Measure(Shape shape, Counter calls)
    {
        return shape.Area(calls);
    }
    public static void Main(string[] args)
    {
        string t5 = MistText.Format(Program.Measure(((Shape)new Square()), new Counter()));
        string t7 = MistText.Format(Program.Pick(1, 2, false));
        Console.WriteLine(((("area=" + t5) + ", pick=") + t7));
    }
}

#nullable enable annotations
namespace Snippet;
public interface Shape
{
    public int Area(Counter arg0);
}

#nullable enable annotations
namespace Snippet;
public class Counter
{
    public int Calls;
}

#nullable enable annotations
namespace Snippet;
public class Square : Shape
{
    public int Side = Square.Initialize_Side();
    public int Area(Counter calls)
    {
        return ((this.Side * this.Side) + calls.Calls);
    }
    internal static int Initialize_Side()
    {
        return 4;
    }
}
