using global::Standard;

namespace Snippet;

public interface IRank<T>
{
    int Rank();
}

public class Knight : global::Snippet.IRank<global::Snippet.Knight>
{
    public int Rank()
    {
        return 3;
    }

    public Knight()
    {
    }

    public static Knight __CreateDefault()
    {
        return new Knight();
    }
}

public class Rook : global::Snippet.IRank<global::Snippet.Rook>
{
    public int Rank()
    {
        return 5;
    }

    public Rook()
    {
    }

    public static Rook __CreateDefault()
    {
        return new Rook();
    }
}

public class Program
{
    public static void Main(string[] cmdArgs)
    {
        global::Snippet.Ladder_2<global::Snippet.Knight, global::Snippet.Rook> ladder = new global::Snippet.Ladder_2<global::Snippet.Knight, global::Snippet.Rook>();
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"width={ladder.Width()}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
