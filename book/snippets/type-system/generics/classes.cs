#nullable enable annotations
using Console = System.Console;
public static class __MistEntry
{
    public static int Main(string[] args)
    {
        Console.WriteLine(MistText.Format(((object)new Snippet.GenericBox_Of_Int32(42).GetItem())));
        return 0;
    }
}

#nullable enable annotations
namespace Snippet;
public class GenericBox_Of_Int32
{
    private int item;
    public GenericBox_Of_Int32(int item)
    {
        this.item = item;
    }
    public int GetItem()
    {
        return this.item;
    }
}
