#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        int statusValue = ((int)HttpStatus.Ok);
        Direction t2 = Direction.North;
        string dirValue = t2.Value;
        byte colorValue = ((byte)Color.Red);
        CardinalDir t4 = CardinalDir.Up;
        Vec2 upVec = t4.Value;
        Console.WriteLine(("HttpStatus.Ok as int = " + MistText.Format(statusValue)));
        Console.WriteLine(("Direction.North as string = " + dirValue));
        Console.WriteLine(("Color.Red as byte = " + MistText.Format(colorValue)));
        Console.WriteLine(("CardinalDir.Up as Vec2 = " + upVec.Describe()));
    }
}
