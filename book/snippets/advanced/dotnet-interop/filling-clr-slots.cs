using global::Standard;
using global::System.Collections.ObjectModel;

namespace Snippet;

public class Loud : global::System.Collections.ObjectModel.Collection<int>
{
    public int inserts;

    protected override void InsertItem(int index, int item)
    {
        this.inserts = this.inserts + 1;
    }
}

public class Program
{
    public static void Main(string[] args)
    {
        global::Snippet.Loud loud = new global::Snippet.Loud();
        loud.Add(1);
        global::System.Collections.ObjectModel.Collection<int> collection = loud;
        collection.Add(2);
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"inserts={loud.inserts} count={loud.Count}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
