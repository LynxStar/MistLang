using global::Standard;

namespace Snippet;

public class Program
{
    private static int ComputeScore()
    {
        return 85;
    }

    public static void Main(string[] args)
    {
        {
            if (global::Snippet.Program.ComputeScore() is var score and > 0)
            {
                global::System.Console.WriteLine(global::System.FormattableString.Invariant($"Positive score: {score}"));
            }
        }
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
