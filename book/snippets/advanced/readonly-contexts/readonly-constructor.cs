using global::Standard;

namespace Snippet;

public class PrivilegeRemovalDemo
{
    public readonly int X;
    public readonly int Y;

    public PrivilegeRemovalDemo(int x, int y)
    {
        this.X = default(int);
        this.Y = default(int);
        this.X = x;
        this.Y = y;
        {
            int sum = this.X + this.Y;
        }
    }

    public string Describe()
    {
        return global::System.FormattableString.Invariant($"PrivilegeRemovalDemo(X={this.X}, Y={this.Y})");
    }
}
