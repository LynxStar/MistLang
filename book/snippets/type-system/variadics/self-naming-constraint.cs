#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] cmdArgs)
    {
        Ladder_Of_Pack_Of_Snippet_Knight_And_Snippet_Rook ladder = new Ladder_Of_Pack_Of_Snippet_Knight_And_Snippet_Rook();
        Console.WriteLine(("width=" + MistText.Format(ladder.Width())));
    }
}

#nullable enable annotations
namespace Snippet;
public class Knight : IRank_Of_Snippet_Knight
{
    public int Rank()
    {
        return 3;
    }
}

#nullable enable annotations
namespace Snippet;
public interface IRank_Of_Snippet_Knight
{
    public int Rank();
}

#nullable enable annotations
namespace Snippet;
public class Rook : IRank_Of_Snippet_Rook
{
    public int Rank()
    {
        return 5;
    }
}

#nullable enable annotations
namespace Snippet;
public interface IRank_Of_Snippet_Rook
{
    public int Rank();
}

#nullable enable annotations
namespace Snippet;
public class Ladder_Of_Pack_Of_Snippet_Knight_And_Snippet_Rook
{
    public int Width()
    {
        return 2;
    }
}
