#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        System.Func<int, Item> t4 = (int i) =>
        {
            return new Item(("item-" + MistText.Format(i)));
        };
        Item[] t5 = new Item[5];
        int index = 0;
        while ((index < 5))
        {
            Item t7 = t4(index);
            t5[index] = t7;
            index = (index + 1);
        }
        Item[] items = t5;
        Console.WriteLine(items[0].Name);
        Console.WriteLine(items[4].Name);
    }
}

#nullable enable annotations
namespace Snippet;
public class Item
{
    public string Name;
    public Item(string name)
    {
        this.Name = name;
    }
}
