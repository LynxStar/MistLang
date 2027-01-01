#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        int temp = 75;
        int t1 = temp;
        string comfort = ((t1 < 32) ? "Freezing" : ((t1 < 60) ? "Cold" : ((t1 <= 80) ? "Comfortable" : "Hot")));
        string t6 = MistText.Format(temp);
        string t7 = comfort;
        Console.WriteLine(((("Temperature " + t6) + " => ") + t7));
        int score = 85;
        int t11 = score;
        string grade = (((t11 >= 90) && (t11 <= 100)) ? "A" : (((t11 >= 80) && (t11 < 90)) ? "B" : (((t11 >= 70) && (t11 < 80)) ? "C" : (((t11 >= 60) && (t11 < 70)) ? "D" : "F"))));
        string t25 = MistText.Format(score);
        string t26 = grade;
        Console.WriteLine(((("Score " + t25) + " => Grade ") + t26));
    }
}
