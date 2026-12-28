#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Loud loud = new Loud();
        loud.Add(1);
        System.Collections.ObjectModel.Collection<int> collection = ((System.Collections.ObjectModel.Collection<int>)loud);
        collection.Add(2);
        string t4 = MistText.Format(loud.inserts);
        string t6 = MistText.Format(loud.Count);
        Console.WriteLine(((("inserts=" + t4) + " count=") + t6));
    }
}

#nullable enable annotations
namespace Snippet;
public class Loud : System.Collections.ObjectModel.Collection<int>
{
    public int inserts;
    protected override void InsertItem(int index, int item)
    {
        int t2 = (this.inserts + 1);
        this.inserts = t2;
    }
}
