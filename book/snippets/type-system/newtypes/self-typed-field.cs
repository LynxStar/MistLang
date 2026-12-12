using global::Standard;

namespace Snippet;

public class Node : global::Standard.IClonable<global::Snippet.Node>
{
    public int Item;
    public global::Snippet.Node? Next;

    public Node(int item, global::Snippet.Node? next)
    {
        this.Item = default(int);
        this.Next = null;
        this.Item = item;
        this.Next = next;
    }

    public global::Snippet.Node Clone()
    {
        return new global::Snippet.Node(this.Item, this.Next?.Clone());
    }
}

public class Chain : global::Standard.IClonable<global::Snippet.Chain>
{
    public int Item;
    public global::Snippet.Chain? Next;

    public Chain(int item, global::Snippet.Chain? next)
    {
        this.Item = default(int);
        this.Next = null;
        this.Item = item;
        this.Next = next;
    }

    public global::Snippet.Chain Clone()
    {
        return new global::Snippet.Chain(this.Item, this.Next?.Clone());
    }

    public static explicit operator global::Snippet.Chain(global::Snippet.Node @this)
    {
        return new global::Snippet.Chain(@this.Item, (@this.Next is { } __converted277 ? (global::Snippet.Chain)(__converted277) : null));
    }
}

public class Program
{
    public static string Spell(global::Snippet.Chain? head)
    {
        string text = "";
        global::Snippet.Chain? cursor = head;
        {
            while (cursor is global::Snippet.Chain here)
            {
                text = global::System.FormattableString.Invariant($"{text} {here.Item}");
                cursor = here.Next;
            }
        }
        return text;
    }

    public static void Main(string[] args)
    {
        global::Snippet.Node? end = null;
        global::Snippet.Node nodes = new global::Snippet.Node(1, new global::Snippet.Node(2, end));
        global::Snippet.Chain chain = ((global::Snippet.Chain)(nodes));
        {
            if (nodes.Next is global::Snippet.Node second)
            {
                second.Item = 99;
            }
        }
        global::System.Console.WriteLine($"chain{Spell(chain)}");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
