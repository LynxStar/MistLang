#nullable enable annotations
using Console = System.Console;
namespace Snippet;
internal class Program
{
    public static void Main(string[] args)
    {
        object point = new { X = 10, Y = 20 };
        object t1 = point;
        int t2 = ((int)t1.GetType().GetProperty("X").GetValue(t1));
        object t3 = point;
        int sum = (t2 + ((int)t3.GetType().GetProperty("Y").GetValue(t3)));
        object t5 = point;
        string t7 = MistText.Format(((int)t5.GetType().GetProperty("X").GetValue(t5)));
        object t8 = point;
        string t10 = MistText.Format(((int)t8.GetType().GetProperty("Y").GetValue(t8)));
        string t11 = MistText.Format(sum);
        Console.WriteLine(((((("X=" + t7) + " Y=") + t10) + " sum=") + t11));
        object first = new { X = 1, Y = 2 };
        object second = new { X = 10, Y = 20 };
        second = first;
        object t17 = second;
        string t19 = MistText.Format(((int)t17.GetType().GetProperty("X").GetValue(t17)));
        object t20 = second;
        string t22 = MistText.Format(((int)t20.GetType().GetProperty("Y").GetValue(t20)));
        Console.WriteLine(((("X=" + t19) + " Y=") + t22));
    }
}
