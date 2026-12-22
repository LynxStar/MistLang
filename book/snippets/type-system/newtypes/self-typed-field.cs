using Standard;

namespace Snippet;

public class Node : IClonable<Node>
{
    public int Item;
    public Node? Next;

    public Node(int item, Node? next)
    {
        this.Item = default(int);
        this.Next = null;
        this.Item = item;
        this.Next = next;
    }

    public Node Clone()
    {
        return new Node(this.Item, this.Next?.Clone());
    }
}

public class Chain : IClonable<Chain>
{
    public int Item;
    public Chain? Next;

    public Chain(int item, Chain? next)
    {
        this.Item = default(int);
        this.Next = null;
        this.Item = item;
        this.Next = next;
    }

    public Chain Clone()
    {
        return new Chain(this.Item, this.Next?.Clone());
    }

    public static explicit operator Chain(Node @this)
    {
        return new Chain(@this.Item, (@this.Next is { } __converted277 ? (Chain)(__converted277) : null));
    }
}

public class Program
{
    public static string Spell(Chain? head)
    {
        string text = "";
        Chain? cursor = head;
        {
            while (cursor is Chain here)
            {
                text = System.FormattableString.Invariant($"{text} {here.Item}");
                cursor = here.Next;
            }
        }
        return text;
    }

    public static void Main(string[] args)
    {
        Node? end = null;
        Node nodes = new Node(1, new Node(2, end));
        Chain chain = ((Chain)(nodes));
        {
            if (nodes.Next is Node second)
            {
                second.Item = 99;
            }
        }
        System.Console.WriteLine($"chain{Spell(chain)}");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
