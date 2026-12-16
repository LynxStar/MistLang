using Standard;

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
        Item[] items = MistArray.Generate<Item>(5, (int i) => new Item(System.FormattableString.Invariant($"item-{i}")));
        System.Console.WriteLine(items[0].Name);
        System.Console.WriteLine(items[4].Name);
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
