#nullable enable annotations
namespace Snippet;
public class PrivilegeRemovalDemo
{
    public readonly int X;
    public readonly int Y;
    public PrivilegeRemovalDemo(int x, int y)
    {
        this.X = x;
        this.Y = y;
        {
            int sum = (this.X + this.Y);
        }
    }
    public string Describe()
    {
        string t2 = MistText.Format(this.X);
        string t4 = MistText.Format(this.Y);
        return (((("PrivilegeRemovalDemo(X=" + t2) + ", Y=") + t4) + ")");
    }
}
