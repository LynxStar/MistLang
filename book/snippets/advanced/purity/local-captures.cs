#nullable enable annotations
using Console = System.Console;
namespace PurityCaptures;
public class Program
{
    public static int Spread()
    {
        System.Collections.Generic.List<int> readings = new System.Collections.Generic.List<int>();
        System.Action<int> record = (int value) =>
        {
            readings.Add(value);
        };
        int Widest()
        {
            int lo = 1000;
            int hi = 0;
            {
                System.Collections.Generic.List<int>.Enumerator t3 = readings.GetEnumerator();
                while (t3.MoveNext())
                {
                    int r = t3.Current;
                    if ((r < lo))
                    {
                        lo = r;
                    }
                    if ((r > hi))
                    {
                        hi = r;
                    }
                }
            }
            return (hi - lo);
        }
        record(3);
        record(9);
        record(4);
        return Widest();
    }
    public static void Main(string[] args)
    {
        Console.WriteLine(("Spread()=" + MistText.Format(Program.Spread())));
    }
}
