#nullable enable annotations
public static class __MistEntry
{
    public static int Main(string[] args)
    {
        string message = "Hello from Mist!";
        int total = 0;
        Snippet.Point origin = new Snippet.Point(0, 0);
        return 0;
    }
}

#nullable enable annotations
namespace Snippet;
public class Point
{
    public int X;
    public int Y;
    public Point(int x, int y)
    {
        this.X = x;
        this.Y = y;
    }
}
