using Namespaces.Models;
using Namespaces.Models.Game;
using Standard;

namespace Namespaces;

public class Program
{
    public static void Main(string[] args)
    {
        Player player = new Player("Alice", 100);
        System.Console.WriteLine(player.Describe());
        GameState state = new GameState(1, true);
        System.Console.WriteLine(state.Summary());
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
