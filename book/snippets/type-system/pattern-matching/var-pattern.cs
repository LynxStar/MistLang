#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    private static int ComputeScore()
    {
        return 85;
    }
    public static void Main(string[] args)
    {
        int score = default(int);
        {
            int t1 = Program.ComputeScore();
            score = t1;
            if ((t1 > 0))
            {
                Console.WriteLine(("Positive score: " + MistText.Format(score)));
            }
        }
    }
}
