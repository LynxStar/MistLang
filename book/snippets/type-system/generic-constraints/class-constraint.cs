#nullable enable annotations
using Console = System.Console;
public static class __MistEntry
{
    public static int Main(string[] args)
    {
        Console.WriteLine(new Snippet.RefOnly_Of_String("hello").Show());
        return 0;
    }
}

#nullable enable annotations
namespace Snippet;
internal class RefOnly_Of_String
{
    public string Item;
    public RefOnly_Of_String(string item)
    {
        this.Item = item;
    }
    public string Show()
    {
        return ("RefOnly: " + this.Item);
    }
}
