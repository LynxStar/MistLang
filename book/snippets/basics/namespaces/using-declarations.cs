#nullable enable annotations
using Console = System.Console;
namespace Namespaces;
public class Program
{
    public static void Main(string[] args)
    {
        Models.Player player = new Models.Player("Alice", 100);
        Console.WriteLine(player.Describe());
        Models.Game.GameState state = new Models.Game.GameState(1, true);
        Console.WriteLine(state.Summary());
    }
}
