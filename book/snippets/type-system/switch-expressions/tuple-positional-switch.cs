#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Season weather = Season.Winter;
        Season region = Season.Summer;
        Season t1 = weather;
        Season t2 = region;
        string t3;
        Season t4 = Season.Winter;
        bool t6;
        if (object.Equals(t1, t4))
        {
            Season t7 = Season.Winter;
            t6 = object.Equals(t2, t7);
        }
        else
        {
            t6 = false;
        }
        if (t6)
        {
            t3 = "stay indoors";
        }
        else
        {
            Season t9 = Season.Summer;
            bool t11;
            if (object.Equals(t1, t9))
            {
                Season t12 = Season.Summer;
                t11 = object.Equals(t2, t12);
            }
            else
            {
                t11 = false;
            }
            if (t11)
            {
                t3 = "stay hydrated";
            }
            else
            {
                Season t14 = Season.Winter;
                if ((object.Equals(t1, t14) && true))
                {
                    t3 = "pack warm layers";
                }
                else
                {
                    Season t17 = Season.Winter;
                    t3 = (object.Equals(t2, t17) ? "expect cold snap" : "no advisory");
                }
            }
        }
        string advisory = t3;
        Console.WriteLine(("advisory: " + advisory));
    }
}

#nullable enable annotations
namespace Snippet;
public enum Season : byte
{
    Spring = 0,
    Summer = 1,
    Autumn = 2,
    Winter = 3,
}
