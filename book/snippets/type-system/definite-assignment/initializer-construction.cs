using global::Standard;

namespace Snippet;

public class Item
{
    public string Name;

    public Item(string name)
    {
        this.Name = "";
        this.Name = name;
    }
}

public class Program
{
    public static void Main(string[] args)
    {
        global::Snippet.Item[] items = global::MistArray.Generate<global::Snippet.Item>(5, (int i) => new global::Snippet.Item(global::System.FormattableString.Invariant($"item-{i}")));
        global::System.Console.WriteLine(items[0].Name);
        global::System.Console.WriteLine(items[4].Name);
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
