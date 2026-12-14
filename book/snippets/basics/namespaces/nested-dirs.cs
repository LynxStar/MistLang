using global::Standard;

namespace Snippet;

public class Player
{
    private string name;
    private int health;

    public Player(string name, int health)
    {
        this.name = "";
        this.health = default(int);
        this.name = name;
        this.health = health;
    }

    public string Describe()
    {
        return global::System.FormattableString.Invariant($"Player: {this.name}, HP: {this.health}");
    }
}
