using global::Standard;

namespace Snippet;

public sealed record class Season(byte Value)
{
    public static readonly Season Spring = new Season(0);
    public static readonly Season Summer = new Season(1);
    public static readonly Season Autumn = new Season(2);
    public static readonly Season Winter = new Season(3);

    public static implicit operator byte(Season e) => e.Value;

    public static explicit operator Season?(byte value)
    {
        if(Equals(value, global::Snippet.Season.Spring.Value)) return global::Snippet.Season.Spring;
        if(Equals(value, global::Snippet.Season.Summer.Value)) return global::Snippet.Season.Summer;
        if(Equals(value, global::Snippet.Season.Autumn.Value)) return global::Snippet.Season.Autumn;
        if(Equals(value, global::Snippet.Season.Winter.Value)) return global::Snippet.Season.Winter;
        return null;
    }

    public override string ToString()
    {
        if(ReferenceEquals(this, global::Snippet.Season.Spring)) return "Spring";
        if(ReferenceEquals(this, global::Snippet.Season.Summer)) return "Summer";
        if(ReferenceEquals(this, global::Snippet.Season.Autumn)) return "Autumn";
        if(ReferenceEquals(this, global::Snippet.Season.Winter)) return "Winter";
        return Value.ToString(global::System.Globalization.CultureInfo.InvariantCulture);
    }
}

public class Program
{
    public static void Main(string[] args)
    {
        global::Snippet.Season weather = global::Snippet.Season.Winter;
        global::Snippet.Season region = global::Snippet.Season.Summer;
        string advisory = (weather, region) switch { (var __e1, var __e2) when __e1 == global::Snippet.Season.Winter && __e2 == global::Snippet.Season.Winter => "stay indoors", (var __e3, var __e4) when __e3 == global::Snippet.Season.Summer && __e4 == global::Snippet.Season.Summer => "stay hydrated", (var __e5, var _) when __e5 == global::Snippet.Season.Winter => "pack warm layers", (var _, var __e6) when __e6 == global::Snippet.Season.Winter => "expect cold snap", var _ => "no advisory" };
        global::System.Console.WriteLine($"advisory: {advisory}");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
