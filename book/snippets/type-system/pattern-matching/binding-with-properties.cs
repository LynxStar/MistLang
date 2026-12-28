#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Shape shape = ((Shape)new Circle(8));
        Circle c = default(Circle);
        {
            Shape t2 = shape;
            bool t3 = (((object)t2) is Circle);
            if (t3)
            {
                c = ((Circle)((object)t2));
                Console.WriteLine(("Narrowed to Circle, radius = " + MistText.Format(c.__storage_Radius)));
                if ((c.__storage_Radius > 5))
                {
                    Console.WriteLine("It's a big circle");
                }
            }
        }
    }
}

#nullable enable annotations
namespace Snippet;
public class Shape
{
    internal string __storage_Kind;
    public Shape(string kind)
    {
        this.__storage_Kind = kind;
    }
    public string Kind
    {
        get
        {
            return this.__storage_Kind;
        }
    }
}

#nullable enable annotations
namespace Snippet;
public class Circle : Shape
{
    internal int __storage_Radius;
    public Circle(int radius) : base("circle")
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
