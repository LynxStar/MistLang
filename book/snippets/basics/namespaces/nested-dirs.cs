#nullable enable annotations
namespace Snippet;
public class Player
{
    private string name;
    private int health;
    public Player(string name, int health)
    {
        this.name = name;
        this.health = health;
    }
    public string Describe()
    {
        string t1 = this.name;
        string t3 = MistText.Format(this.health);
        return ((("Player: " + t1) + ", HP: ") + t3);
    }
}
