using Standard;

namespace Snippet;

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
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

    private Vec2(int p0, int p1, Mist.Emission.CSharp.__StructInit marker)
    {
        this.x = p0;
        this.y = p1;
    }

    internal static Vec2 __FromParts(int p0, int p1, Mist.Emission.CSharp.__StructInit marker)
    {
        return new Vec2(p0, p1, default(Mist.Emission.CSharp.__StructInit));
    }

    public string Describe()
    {
        return System.FormattableString.Invariant($"({this.x}, {this.y})");
    }
}

public readonly struct CardinalDir : System.IEquatable<CardinalDir>
{
    private byte numberλ { get; init; }

    public static readonly CardinalDir Up = new CardinalDir { numberλ = 0 };
    public static readonly CardinalDir Down = new CardinalDir { numberλ = 1 };
    public static readonly CardinalDir Left = new CardinalDir { numberλ = 2 };
    public static readonly CardinalDir Right = new CardinalDir { numberλ = 3 };

    private static readonly System.Runtime.CompilerServices.StrongBox<Vec2>? UpλHeld = new System.Runtime.CompilerServices.StrongBox<Vec2>(new Vec2(0, 1));
    private static readonly System.Runtime.CompilerServices.StrongBox<Vec2>? DownλHeld = new System.Runtime.CompilerServices.StrongBox<Vec2>(new Vec2(0, -1));
    private static readonly System.Runtime.CompilerServices.StrongBox<Vec2>? LeftλHeld = new System.Runtime.CompilerServices.StrongBox<Vec2>(new Vec2(-1, 0));
    private static readonly System.Runtime.CompilerServices.StrongBox<Vec2>? RightλHeld = new System.Runtime.CompilerServices.StrongBox<Vec2>(new Vec2(1, 0));

    public Vec2 Value => numberλ switch
    {
        1 => Snippet.CardinalDir.DownλHeld!.Value,
        2 => Snippet.CardinalDir.LeftλHeld!.Value,
        3 => Snippet.CardinalDir.RightλHeld!.Value,
        _ => Snippet.CardinalDir.UpλHeld!.Value,
    };

    public static implicit operator Vec2(CardinalDir e) => e.Value;

    public static explicit operator CardinalDir?(Vec2 value)
    {
        if(Equals(value, Snippet.CardinalDir.UpλHeld!.Value)) return Snippet.CardinalDir.Up;
        if(Equals(value, Snippet.CardinalDir.DownλHeld!.Value)) return Snippet.CardinalDir.Down;
        if(Equals(value, Snippet.CardinalDir.LeftλHeld!.Value)) return Snippet.CardinalDir.Left;
        if(Equals(value, Snippet.CardinalDir.RightλHeld!.Value)) return Snippet.CardinalDir.Right;
        return null;
    }

    public CardinalDir(Vec2 value) : this(value, null) { }

    [System.Text.Json.Serialization.JsonConstructor]
    private CardinalDir(Vec2 value, string? Writtenλ) => this = Readλ(value, Writtenλ) ?? throw new System.Text.Json.JsonException("The value is no variant of the enum 'CardinalDir'.");

    [System.Text.Json.Serialization.JsonInclude]
    [System.Text.Json.Serialization.JsonPropertyName("Member")]
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    private string? Writtenλ { get { try { return Readλ(System.Text.Json.JsonSerializer.Deserialize<Vec2>(System.Text.Json.JsonSerializer.Serialize<Vec2>(Value))!, null)?.numberλ == numberλ ? null : ToString(); } catch { return null; } } }

    private static CardinalDir? Readλ(Vec2 value, string? member)
    {
        if(member is null && (CardinalDir?)value is { } equal) return equal;
        var read = System.Text.Json.JsonSerializer.Serialize<Vec2>(value);
        CardinalDir? found = null;
        if((member is null || member == "Up") && Equals(System.Text.Json.JsonSerializer.Serialize<Vec2>(Snippet.CardinalDir.Up.Value), read)) { if(found is not null) return null; found = Snippet.CardinalDir.Up; }
        if((member is null || member == "Down") && Equals(System.Text.Json.JsonSerializer.Serialize<Vec2>(Snippet.CardinalDir.Down.Value), read)) { if(found is not null) return null; found = Snippet.CardinalDir.Down; }
        if((member is null || member == "Left") && Equals(System.Text.Json.JsonSerializer.Serialize<Vec2>(Snippet.CardinalDir.Left.Value), read)) { if(found is not null) return null; found = Snippet.CardinalDir.Left; }
        if((member is null || member == "Right") && Equals(System.Text.Json.JsonSerializer.Serialize<Vec2>(Snippet.CardinalDir.Right.Value), read)) { if(found is not null) return null; found = Snippet.CardinalDir.Right; }
        return found;
    }

    public bool Equals(CardinalDir other) => numberλ == other.numberλ || System.Collections.Generic.EqualityComparer<Vec2>.Default.Equals(Value, other.Value);

    public override bool Equals(object? other) => other is CardinalDir variant && Equals(variant);

    public override int GetHashCode() => Value is { } value ? System.Collections.Generic.EqualityComparer<Vec2>.Default.GetHashCode(value) : 0;

    public static bool operator ==(CardinalDir left, CardinalDir right) => left.Equals(right);

    public static bool operator !=(CardinalDir left, CardinalDir right) => !left.Equals(right);

    public override string ToString() => numberλ switch
    {
        1 => "Down",
        2 => "Left",
        3 => "Right",
        _ => "Up",
    };
}
