using global::Namespaces.Models;
using global::Namespaces.Models.Game;
using global::Standard;

namespace Namespaces;

public class Program
{
    public static void Main(string[] args)
    {
        global::Namespaces.Models.Player player = new global::Namespaces.Models.Player("Alice", 100);
        global::System.Console.WriteLine(player.Describe());
        global::Namespaces.Models.Game.GameState state = new global::Namespaces.Models.Game.GameState(1, true);
        global::System.Console.WriteLine(state.Summary());
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
