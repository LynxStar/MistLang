using global::Standard;

namespace Snippet;

public class Item
{
    public int value;

    public Item(int v)
    {
        this.value = default(int);
        this.value = v;
    }

    public int GetValue()
    {
        return this.value;
    }
}

public class Program
{
    public static void Main(string[] args)
    {
        global::Snippet.Item? present = new global::Snippet.Item(5);
        global::Snippet.Item? absent = null;
        int? result1 = present?.GetValue();
        int? result2 = absent?.GetValue();
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"present?.GetValue()={(object?)result1 ?? "Void"}"));
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"absent?.GetValue()={(object?)result2 ?? "Void"}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
