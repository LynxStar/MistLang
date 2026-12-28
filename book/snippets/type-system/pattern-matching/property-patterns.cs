#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Circle bigCircle = new Circle(10);
        if ((bigCircle.__storage_Radius > 5))
        {
            Console.WriteLine("Found a circle with radius > 5");
        }
    }
}

#nullable enable annotations
namespace Snippet;
public class Circle
{
    internal int __storage_Radius;
    public Circle(int radius)
    {
        this.__storage_Radius = radius;
    }
    public int Radius
    {
        get
        {
            return this.__storage_Radius;
        }
    }
}
