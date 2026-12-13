using global::Standard;

namespace Snippet;

public interface IShape
{
    int Area();
}

[global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
public struct Circle : global::Snippet.IShape
{
    private Circle(global::Mist.Emission.CSharp.__StructInit marker)
    {
    }

    internal static Circle __FromParts(global::Mist.Emission.CSharp.__StructInit marker)
    {
        return new Circle(default(global::Mist.Emission.CSharp.__StructInit));
    }

    public readonly int Area()
    {
        return 3;
    }

    public Circle()
    {
    }

    public static Circle __CreateDefault()
    {
        return new Circle();
    }
}

[global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
public struct Square : global::Snippet.IShape
{
    private Square(global::Mist.Emission.CSharp.__StructInit marker)
    {
    }

    internal static Square __FromParts(global::Mist.Emission.CSharp.__StructInit marker)
    {
        return new Square(default(global::Mist.Emission.CSharp.__StructInit));
    }

    public readonly int Area()
    {
        return 4;
    }

    public Square()
    {
    }

    public static Square __CreateDefault()
    {
        return new Square();
    }
}

public class Program
{
    public static void Main(string[] cmdArgs)
    {
        global::Snippet.ShapePair_2<global::Snippet.Circle, global::Snippet.Square> pair = new global::Snippet.ShapePair_2<global::Snippet.Circle, global::Snippet.Square>((new global::Snippet.Circle(), new global::Snippet.Square()));
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"area={pair.TotalArea()}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
