#nullable enable annotations
using Console = System.Console;
namespace VolumeExample;
public class Program
{
    public static void SetVolume(int level)
    {
        Console.WriteLine((("Volume " + MistText.Format(level)) + "%"));
    }
    public static void LouderBefore(int level)
    {
        if ((level <= 90))
        {
            int next = (level + 10);
            int checkedLevel = default(int);
            {
                int t4 = next;
                bool t8;
                if (((t4 >= 0) && (t4 <= 100)))
                {
                    checkedLevel = t4;
                    t8 = true;
                }
                else
                {
                    t8 = false;
                }
                if (t8)
                {
                    Program.SetVolume(checkedLevel);
                }
            }
        }
    }
    public static void Louder(int level)
    {
        if ((level <= 90))
        {
            int next = (level + 10);
            Program.SetVolume(next);
        }
    }
    public static void Main()
    {
        int t1 = ((int)80);
        Program.LouderBefore(t1);
        int t2 = ((int)90);
        Program.LouderBefore(t2);
        int t3 = ((int)95);
        Program.LouderBefore(t3);
        int t4 = ((int)80);
        Program.Louder(t4);
        int t5 = ((int)90);
        Program.Louder(t5);
        int t6 = ((int)95);
        Program.Louder(t6);
    }
}
