using global::Standard;

namespace Snippet;

public class Program
{
    public static void Main(string[] args)
    {
        global::Snippet.Direction d = global::Snippet.Direction.North;
        bool isNorth = (d == global::Snippet.Direction.North);
        bool isSouth = (d == global::Snippet.Direction.South);
        global::System.Console.WriteLine($"d is Direction.North = {isNorth}");
        global::System.Console.WriteLine($"d is Direction.South = {isSouth}");
        global::Snippet.Color c = global::Snippet.Color.Green;
        bool isGreen = (c == global::Snippet.Color.Green);
        bool isRed = (c == global::Snippet.Color.Red);
        global::System.Console.WriteLine($"c is Color.Green = {isGreen}");
        global::System.Console.WriteLine($"c is Color.Red = {isRed}");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
