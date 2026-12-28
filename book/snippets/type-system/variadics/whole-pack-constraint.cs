#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] cmdArgs)
    {
        ShapePair_Of_Pack_Of_Snippet_Circle_And_Snippet_Square pair = new ShapePair_Of_Pack_Of_Snippet_Circle_And_Snippet_Square(new System.ValueTuple<Circle, Square>(new Circle(), new Square()));
        Console.WriteLine(("area=" + MistText.Format(pair.TotalArea())));
    }
}

#nullable enable annotations
namespace Snippet;
public interface IShape
{
    public int Area();
}

#nullable enable annotations
namespace Snippet;
public struct Circle : IShape
{
    public readonly int Area()
    {
        return 3;
    }
}

#nullable enable annotations
namespace Snippet;
public struct Square : IShape
{
    public readonly int Area()
    {
        return 4;
    }
}

#nullable enable annotations
namespace Snippet;
public struct ShapePair_Of_Pack_Of_Snippet_Circle_And_Snippet_Square
{
    public System.ValueTuple<Circle, Square> Shape;
    public ShapePair_Of_Pack_Of_Snippet_Circle_And_Snippet_Square(System.ValueTuple<Circle, Square> shapes)
    {
        this.Shape = shapes;
    }
    public int TotalArea()
    {
        return (this.Shape.Item1.Area() + this.Shape.Item2.Area());
    }
}
