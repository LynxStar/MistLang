#nullable enable annotations
namespace Snippet;
public readonly struct Vec2
{
    public readonly int x;
    public readonly int y;
    public Vec2(int x, int y)
    {
        this.x = x;
        this.y = y;
    }
    public string Describe()
    {
        string t2 = MistText.Format(this.x);
        string t4 = MistText.Format(this.y);
        return (((("(" + t2) + ", ") + t4) + ")");
    }
}

#nullable enable annotations
using HashCode = System.HashCode;
namespace Snippet;
public readonly struct CardinalDir
{
    internal readonly byte __position;
    public static readonly CardinalDir Up = new CardinalDir(0, true);
    public static readonly CardinalDir Down = new CardinalDir(1, true);
    public static readonly CardinalDir Left = new CardinalDir(2, true);
    public static readonly CardinalDir Right = new CardinalDir(3, true);
    private static readonly Vec2 __payload0 = Snippet.CardinalDir.Initialize_Up();
    private static readonly Vec2 __payload1 = Snippet.CardinalDir.Initialize_Down();
    private static readonly Vec2 __payload2 = Snippet.CardinalDir.Initialize_Left();
    private static readonly Vec2 __payload3 = Snippet.CardinalDir.Initialize_Right();
    internal static Vec2 Initialize_Up()
    {
        return new Vec2(0, 1);
    }
    internal static Vec2 Initialize_Down()
    {
        int t1 = unchecked(-(1));
        return new Vec2(0, t1);
    }
    internal static Vec2 Initialize_Left()
    {
        int t1 = unchecked(-(1));
        return new Vec2(t1, 0);
    }
    internal static Vec2 Initialize_Right()
    {
        return new Vec2(1, 0);
    }
    private CardinalDir(byte tag, bool __1)
    {
        this.__position = tag;
    }
    public Vec2 Value
    {
        get
        {
            if ((this.__position == 0))
            {
                return Snippet.CardinalDir.__payload0;
            }
            if ((this.__position == 1))
            {
                return Snippet.CardinalDir.__payload1;
            }
            if ((this.__position == 2))
            {
                return Snippet.CardinalDir.__payload2;
            }
            if ((this.__position == 3))
            {
                return Snippet.CardinalDir.__payload3;
            }
            throw new System.InvalidOperationException();
        }
    }
    public override string ToString()
    {
        if ((this.__position == 0))
        {
            return "Up";
        }
        if ((this.__position == 1))
        {
            return "Down";
        }
        if ((this.__position == 2))
        {
            return "Left";
        }
        if ((this.__position == 3))
        {
            return "Right";
        }
        throw new System.InvalidOperationException();
    }
    public override bool Equals(object other)
    {
        return ((other is CardinalDir) && ((this.__position == ((CardinalDir)other).__position) || object.Equals(this.Value, ((CardinalDir)other).Value)));
    }
    public override int GetHashCode()
    {
        return HashCode.Combine(this.Value);
    }
    public static implicit operator Vec2(CardinalDir member)
    {
        return member.Value;
    }
    [System.Text.Json.Serialization.JsonConstructor]
    public CardinalDir(Vec2 value)
    {
        if (object.Equals(value, Snippet.CardinalDir.__payload0))
        {
            this = Snippet.CardinalDir.Up;
            return;
        }
        if (object.Equals(value, Snippet.CardinalDir.__payload1))
        {
            this = Snippet.CardinalDir.Down;
            return;
        }
        if (object.Equals(value, Snippet.CardinalDir.__payload2))
        {
            this = Snippet.CardinalDir.Left;
            return;
        }
        if (object.Equals(value, Snippet.CardinalDir.__payload3))
        {
            this = Snippet.CardinalDir.Right;
            return;
        }
        if (object.Equals(System.Text.Json.JsonSerializer.Serialize(value), System.Text.Json.JsonSerializer.Serialize(Snippet.CardinalDir.__payload0)))
        {
            this = Snippet.CardinalDir.Up;
            return;
        }
        if (object.Equals(System.Text.Json.JsonSerializer.Serialize(value), System.Text.Json.JsonSerializer.Serialize(Snippet.CardinalDir.__payload1)))
        {
            this = Snippet.CardinalDir.Down;
            return;
        }
        if (object.Equals(System.Text.Json.JsonSerializer.Serialize(value), System.Text.Json.JsonSerializer.Serialize(Snippet.CardinalDir.__payload2)))
        {
            this = Snippet.CardinalDir.Left;
            return;
        }
        if (object.Equals(System.Text.Json.JsonSerializer.Serialize(value), System.Text.Json.JsonSerializer.Serialize(Snippet.CardinalDir.__payload3)))
        {
            this = Snippet.CardinalDir.Right;
            return;
        }
        throw new System.Text.Json.JsonException();
    }
}
