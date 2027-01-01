#nullable enable annotations
using Console = System.Console;
namespace Volume;
public class Program
{
    public static void AdjustVolume(int level)
    {
        Console.WriteLine(MistText.Format(((object)level)));
    }
    public static void Apply(int x)
    {
        int t1 = ((int)50);
        Program.AdjustVolume(t1);
        int p = default(int);
        {
            int t2 = x;
            bool t6;
            if (((t2 >= 0) && (t2 <= 100)))
            {
                p = t2;
                t6 = true;
            }
            else
            {
                t6 = false;
            }
            if (t6)
            {
                Program.AdjustVolume(p);
            }
        }
    }
    public static void ApplyInRange(int x)
    {
        if (((x >= 20) && (x < 70)))
        {
            Program.AdjustVolume(x);
            Program.AdjustVolume((x + 30));
        }
    }
    public static void Main()
    {
        Program.Apply(42);
        Program.Apply(200);
        Program.ApplyInRange(69);
    }
}
