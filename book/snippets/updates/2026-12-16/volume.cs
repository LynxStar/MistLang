using Standard;

namespace VolumeExample;

public class Program
{
    public static void SetVolume(int level)
    {
        System.Console.WriteLine(System.FormattableString.Invariant($"Volume {level}%"));
    }

    public static void LouderBefore(int level)
    {
        if (level <= 90)
        {
            int next = level + 10;
            {
                if (next is int and >= 0 and <= 100 and var checkedLevel)
                {
                    SetVolume(checkedLevel);
                }
            }
        }
    }

    public static void Louder(int level)
    {
        if (level <= 90)
        {
            int next = level + 10;
            SetVolume(next);
        }
    }

    public static void Main()
    {
        LouderBefore(80);
        LouderBefore(90);
        LouderBefore(95);
        Louder(80);
        Louder(90);
        Louder(95);
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
