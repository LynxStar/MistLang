using global::Standard;

namespace Snippet;

public sealed record class Color(byte Value)
{
    public static readonly Color Red = new Color(0);
    public static readonly Color Green = new Color(1);
    public static readonly Color Blue = new Color(2);

    public static implicit operator byte(Color e) => e.Value;

    public static explicit operator Color?(byte value)
    {
        if(Equals(value, global::Snippet.Color.Red.Value)) return global::Snippet.Color.Red;
        if(Equals(value, global::Snippet.Color.Green.Value)) return global::Snippet.Color.Green;
        if(Equals(value, global::Snippet.Color.Blue.Value)) return global::Snippet.Color.Blue;
        return null;
    }

    public override string ToString()
    {
        if(ReferenceEquals(this, global::Snippet.Color.Red)) return "Red";
        if(ReferenceEquals(this, global::Snippet.Color.Green)) return "Green";
        if(ReferenceEquals(this, global::Snippet.Color.Blue)) return "Blue";
        return Value.ToString(global::System.Globalization.CultureInfo.InvariantCulture);
    }
}
