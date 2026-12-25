using Standard;

namespace Snippet;

public class Program
{
    public static void Main(string[] args)
    {
        int statusValue = ((int)HttpStatus.Ok);
        string dirValue = Direction.North;
        byte colorValue = ((byte)Color.Red);
        Vec2 upVec = CardinalDir.Up;
        System.Console.WriteLine(System.FormattableString.Invariant($"HttpStatus.Ok as int = {statusValue}"));
        System.Console.WriteLine($"Direction.North as string = {dirValue}");
        System.Console.WriteLine(System.FormattableString.Invariant($"Color.Red as byte = {colorValue}"));
        System.Console.WriteLine($"CardinalDir.Up as Vec2 = {upVec.Describe()}");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
