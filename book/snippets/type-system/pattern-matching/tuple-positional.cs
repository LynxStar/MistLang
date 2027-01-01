#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        System.ValueTuple<int, int> point = new System.ValueTuple<int, int>(5, 7);
        System.ValueTuple<int, int> t1 = point;
        if (((t1.Item1 > 0) && (t1.Item2 > 0)))
        {
            string t8 = MistText.Format(point.Item1);
            string t10 = MistText.Format(point.Item2);
            Console.WriteLine((((("(" + t8) + ", ") + t10) + ") is in quadrant I"));
        }
    }
}
