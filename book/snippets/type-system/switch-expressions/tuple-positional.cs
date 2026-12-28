#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        System.ValueTuple<int, int> coord = new System.ValueTuple<int, int>(0, 5);
        System.ValueTuple<int, int> t1 = coord;
        string t2;
        if (((t1.Item1 == 0) && (t1.Item2 == 0)))
        {
            t2 = "origin";
        }
        else
        {
            if (((t1.Item1 > 0) && (t1.Item2 > 0)))
            {
                t2 = "quadrant I";
            }
            else
            {
                if (((t1.Item1 < 0) && (t1.Item2 > 0)))
                {
                    t2 = "quadrant II";
                }
                else
                {
                    if (((t1.Item1 < 0) && (t1.Item2 < 0)))
                    {
                        t2 = "quadrant III";
                    }
                    else
                    {
                        if (((t1.Item1 > 0) && (t1.Item2 < 0)))
                        {
                            t2 = "quadrant IV";
                        }
                        else
                        {
                            bool t30;
                            if ((t1.Item1 == 0))
                            {
                                int t31 = t1.Item2;
                                t30 = true;
                            }
                            else
                            {
                                t30 = false;
                            }
                            if (t30)
                            {
                                t2 = "on y-axis";
                            }
                            else
                            {
                                int t32 = t1.Item1;
                                int t33 = t1.Item2;
                                t2 = "unknown";
                            }
                        }
                    }
                }
            }
        }
        string quadrant = t2;
        string t35 = MistText.Format(coord.Item1);
        string t37 = MistText.Format(coord.Item2);
        string t38 = quadrant;
        Console.WriteLine(((((("(" + t35) + ", ") + t37) + ") => ") + t38));
    }
}
