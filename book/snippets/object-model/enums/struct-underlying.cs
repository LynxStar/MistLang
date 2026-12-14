using global::Standard;

namespace Snippet;

[global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
public readonly struct Vec2
{
    public readonly int x;
    public readonly int y;

    public Vec2(int x, int y)
    {
        this.x = default(int);
        this.y = default(int);
        this.x = x;
        this.y = y;
    }

    private Vec2(int p0, int p1, global::Mist.Emission.CSharp.__StructInit marker)
    {
        this.x = p0;
        this.y = p1;
    }

    internal static Vec2 __FromParts(int p0, int p1, global::Mist.Emission.CSharp.__StructInit marker)
    {
        return new Vec2(p0, p1, default(global::Mist.Emission.CSharp.__StructInit));
    }

    public string Describe()
    {
        return global::System.FormattableString.Invariant($"({this.x}, {this.y})");
    }
}

public sealed record class CardinalDir(global::Snippet.Vec2 Value)
{
    public static readonly CardinalDir Up = new CardinalDir(new global::Snippet.Vec2(0, 1));
    public static readonly CardinalDir Down = new CardinalDir(new global::Snippet.Vec2(0, -1));
    public static readonly CardinalDir Left = new CardinalDir(new global::Snippet.Vec2(-1, 0));
    public static readonly CardinalDir Right = new CardinalDir(new global::Snippet.Vec2(1, 0));

    public static implicit operator global::Snippet.Vec2(CardinalDir e) => e.Value;

    public static explicit operator CardinalDir?(global::Snippet.Vec2 value)
    {
        if(Equals(value, global::Snippet.CardinalDir.Up.Value)) return global::Snippet.CardinalDir.Up;
        if(Equals(value, global::Snippet.CardinalDir.Down.Value)) return global::Snippet.CardinalDir.Down;
        if(Equals(value, global::Snippet.CardinalDir.Left.Value)) return global::Snippet.CardinalDir.Left;
        if(Equals(value, global::Snippet.CardinalDir.Right.Value)) return global::Snippet.CardinalDir.Right;
        return null;
    }

    public override string ToString()
    {
        if(ReferenceEquals(this, global::Snippet.CardinalDir.Up)) return "Up";
        if(ReferenceEquals(this, global::Snippet.CardinalDir.Down)) return "Down";
        if(ReferenceEquals(this, global::Snippet.CardinalDir.Left)) return "Left";
        if(ReferenceEquals(this, global::Snippet.CardinalDir.Right)) return "Right";
        return Value.ToString()!;
    }
}
