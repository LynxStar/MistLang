#nullable enable annotations
namespace Snippet;
public class GameState
{
    private int level;
    private bool active;
    public GameState(int level, bool active)
    {
        this.level = level;
        this.active = active;
    }
    public string Summary()
    {
        string t2 = MistText.Format(this.level);
        string t4 = MistText.Format(this.active);
        return ((("Level: " + t2) + ", Active: ") + t4);
    }
}
