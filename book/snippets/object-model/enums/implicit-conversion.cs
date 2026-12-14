using global::Standard;

namespace Snippet;

public class Program
{
    public static void Main(string[] args)
    {
        int statusValue = global::Snippet.HttpStatus.Ok;
        string dirValue = global::Snippet.Direction.North;
        byte colorValue = global::Snippet.Color.Red;
        global::Snippet.Vec2 upVec = global::Snippet.CardinalDir.Up;
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"HttpStatus.Ok as int = {statusValue}"));
        global::System.Console.WriteLine($"Direction.North as string = {dirValue}");
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"Color.Red as byte = {colorValue}"));
        global::System.Console.WriteLine($"CardinalDir.Up as Vec2 = {upVec.Describe()}");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
