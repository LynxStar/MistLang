using Standard;

namespace Snippet;

public readonly struct Season : System.IEquatable<Season>
{
    private readonly byte numberλ;

    private Season(byte number) => numberλ = number;

    public static readonly Season Spring = new Season(0);
    public static readonly Season Summer = new Season(1);
    public static readonly Season Autumn = new Season(2);
    public static readonly Season Winter = new Season(3);

    private static readonly byte SpringλHeld = 0;
    private static readonly byte SummerλHeld = 1;
    private static readonly byte AutumnλHeld = 2;
    private static readonly byte WinterλHeld = 3;

    public byte Value => numberλ switch
    {
        1 => Snippet.Season.SummerλHeld,
        2 => Snippet.Season.AutumnλHeld,
        3 => Snippet.Season.WinterλHeld,
        _ => Snippet.Season.SpringλHeld,
    };

    public static implicit operator byte(Season e) => e.Value;

    public static explicit operator Season?(byte value)
    {
        if(Equals(value, Snippet.Season.SpringλHeld)) return Snippet.Season.Spring;
        if(Equals(value, Snippet.Season.SummerλHeld)) return Snippet.Season.Summer;
        if(Equals(value, Snippet.Season.AutumnλHeld)) return Snippet.Season.Autumn;
        if(Equals(value, Snippet.Season.WinterλHeld)) return Snippet.Season.Winter;
        return null;
    }

    public bool Equals(Season other) => numberλ == other.numberλ;

    public override bool Equals(object? other) => other is Season variant && Equals(variant);

    public override int GetHashCode() => numberλ.GetHashCode();

    public static bool operator ==(Season left, Season right) => left.Equals(right);

    public static bool operator !=(Season left, Season right) => !left.Equals(right);

    public override string ToString() => numberλ switch
    {
        1 => "Summer",
        2 => "Autumn",
        3 => "Winter",
        _ => "Spring",
    };
}

public class Program
{
    public static void Main(string[] args)
    {
        Snippet.Season weather = Snippet.Season.Winter;
        Snippet.Season region = Snippet.Season.Summer;
        string advisory = (weather, region) switch { (var __e1, var __e2) when __e1 == Snippet.Season.Winter && __e2 == Snippet.Season.Winter => "stay indoors", (var __e3, var __e4) when __e3 == Snippet.Season.Summer && __e4 == Snippet.Season.Summer => "stay hydrated", (var __e5, var _) when __e5 == Snippet.Season.Winter => "pack warm layers", (var _, var __e6) when __e6 == Snippet.Season.Winter => "expect cold snap", var _ => "no advisory" };
        System.Console.WriteLine($"advisory: {advisory}");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
