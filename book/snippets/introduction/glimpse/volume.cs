using Standard;

namespace Volume;

public class Program
{
    public static void AdjustVolume(int level)
    {
        System.Console.WriteLine(level.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    public static void Apply(int x)
    {
        AdjustVolume(50);
        {
            if (x is int and >= 0 and <= 100 and var p)
            {
                AdjustVolume(p);
            }
        }
    }

    public static void ApplyInRange(int x)
    {
        if (x >= 20 && x < 70)
        {
            AdjustVolume(x);
            AdjustVolume(x + 30);
        }
    }

    public static void Main()
    {
        Apply(42);
        Apply(200);
        ApplyInRange(69);
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
