using Standard;

namespace Snippet;

public enum Season : byte
{
    Spring = 0,
    Summer = 1,
    Autumn = 2,
    Winter = 3,
}

public class Program
{
    public static void Main(string[] args)
    {
        Season weather = Season.Winter;
        Season region = Season.Summer;
        string advisory = (weather, region) switch { (var __e1, var __e2) when __e1 == Season.Winter && __e2 == Season.Winter => "stay indoors", (var __e3, var __e4) when __e3 == Season.Summer && __e4 == Season.Summer => "stay hydrated", (var __e5, var _) when __e5 == Season.Winter => "pack warm layers", (var _, var __e6) when __e6 == Season.Winter => "expect cold snap", var _ => "no advisory" };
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
