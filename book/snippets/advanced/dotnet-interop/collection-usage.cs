using global::Standard;
using global::System.Collections.Generic;

namespace Snippet;

public class Program
{
    public static void Main(string[] args)
    {
        global::System.Collections.Generic.List<int> list = new global::System.Collections.Generic.List<int>();
        list.Add(10);
        list.Add(20);
        list.Add(30);
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"Count={list.Count}"));
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"First={list[0]}"));
        foreach (int item in list)
        {
            global::System.Console.WriteLine(global::System.FormattableString.Invariant($"Item={item}"));
        }
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
