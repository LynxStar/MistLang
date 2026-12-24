using Standard;

namespace Snippet;

public readonly struct Color : System.IEquatable<Color>
{
    private readonly byte numberλ;

    private Color(byte number) => numberλ = number;

    public static readonly Color Red = new Color(0);
    public static readonly Color Green = new Color(1);
    public static readonly Color Blue = new Color(2);

    private static readonly byte RedλHeld = 0;
    private static readonly byte GreenλHeld = 1;
    private static readonly byte BlueλHeld = 2;

    public byte Value => numberλ switch
    {
        1 => Snippet.Color.GreenλHeld,
        2 => Snippet.Color.BlueλHeld,
        _ => Snippet.Color.RedλHeld,
    };

    public static implicit operator byte(Color e) => e.Value;

    public static explicit operator Color?(byte value)
    {
        if(Equals(value, Snippet.Color.RedλHeld)) return Snippet.Color.Red;
        if(Equals(value, Snippet.Color.GreenλHeld)) return Snippet.Color.Green;
        if(Equals(value, Snippet.Color.BlueλHeld)) return Snippet.Color.Blue;
        return null;
    }

    public bool Equals(Color other) => numberλ == other.numberλ;

    public override bool Equals(object? other) => other is Color variant && Equals(variant);

    public override int GetHashCode() => numberλ.GetHashCode();

    public static bool operator ==(Color left, Color right) => left.Equals(right);

    public static bool operator !=(Color left, Color right) => !left.Equals(right);

    public override string ToString() => numberλ switch
    {
        1 => "Green",
        2 => "Blue",
        _ => "Red",
    };
}
