#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    private static void PrintUserId(int id)
    {
        Console.WriteLine(MistText.Format(((object)id)));
    }
    public static void Main(string[] args)
    {
        int aliasedId = 100;
        int rawId = aliasedId;
        int plainInt = 7;
        Program.PrintUserId(plainInt);
    }
}
