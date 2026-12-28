#nullable enable annotations
using Console = System.Console;
public static class __MistEntry
{
    public static int Main(string[] args)
    {
        Console.WriteLine(new Snippet.ValOnly_Of_Int32(42).Show());
        return 0;
    }
}

#nullable enable annotations
namespace Snippet;
internal class ValOnly_Of_Int32
{
    public int Item;
    public ValOnly_Of_Int32(int item)
    {
        this.Item = item;
    }
    public string Show()
    {
        return ("ValOnly: " + MistText.Format(this.Item));
    }
}
