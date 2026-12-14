using global::Standard;

namespace Snippet;

public class Shape
{
    public Shape(string kind)
    {
        this.Kind = "";
        this.Kind = kind;
    }

    public string Kind { get; }
}

public class Circle : global::Snippet.Shape
{
    public Circle(int radius) : base("circle")
    {
        this.Radius = default(int);
        this.Radius = radius;
    }

    public int Radius { get; }
}

public class Program
{
    public static void Main(string[] args)
    {
        global::Snippet.Shape shape = new global::Snippet.Circle(8);
        {
            if (shape is global::Snippet.Circle c)
            {
                global::System.Console.WriteLine(global::System.FormattableString.Invariant($"Narrowed to Circle, radius = {c.Radius}"));
                if (c is { Radius: > 5 })
                {
                    global::System.Console.WriteLine("It's a big circle");
                }
            }
        }
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
