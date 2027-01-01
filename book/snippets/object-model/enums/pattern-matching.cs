#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Direction d = Direction.North;
        bool isNorth = object.Equals(d, Direction.North);
        bool isSouth = object.Equals(d, Direction.South);
        Console.WriteLine(("d is Direction.North = " + MistText.Format(isNorth)));
        Console.WriteLine(("d is Direction.South = " + MistText.Format(isSouth)));
        Color c = Color.Green;
        bool isGreen = object.Equals(c, Color.Green);
        bool isRed = object.Equals(c, Color.Red);
        Console.WriteLine(("c is Color.Green = " + MistText.Format(isGreen)));
        Console.WriteLine(("c is Color.Red = " + MistText.Format(isRed)));
    }
}
