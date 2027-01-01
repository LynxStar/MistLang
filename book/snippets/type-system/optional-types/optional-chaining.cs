#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Item present = new Item(5);
        Item absent = default(Item);
        System.Nullable<int> t2;
        if ((present is not null))
        {
            t2 = new System.Nullable<int>(present.GetValue());
        }
        else
        {
            t2 = default(System.Nullable<int>);
        }
        System.Nullable<int> result1 = t2;
        System.Nullable<int> t7;
        if ((absent is not null))
        {
            t7 = new System.Nullable<int>(absent.GetValue());
        }
        else
        {
            t7 = default(System.Nullable<int>);
        }
        System.Nullable<int> result2 = t7;
        Console.WriteLine(("present?.GetValue()=" + (result1.HasValue ? MistText.Format(result1.Value) : "Void")));
        Console.WriteLine(("absent?.GetValue()=" + (result2.HasValue ? MistText.Format(result2.Value) : "Void")));
    }
}

#nullable enable annotations
namespace Snippet;
public class Item
{
    public int value;
    public Item(int v)
    {
        this.value = v;
    }
    public int GetValue()
    {
        return this.value;
    }
}
