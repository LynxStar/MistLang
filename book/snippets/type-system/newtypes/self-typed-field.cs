#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static string Spell(Chain? head)
    {
        string text = "";
        Chain cursor = head;
        Chain here = default(Chain);
        while (true)
        {
            Chain t1 = cursor;
            bool t2 = (t1 is not null);
            if (t2)
            {
                here = t1;
            }
            else
            {
                break;
            }
            {
                string t4 = text;
                string t6 = MistText.Format(here.Item);
                text = ((t4 + " ") + t6);
                cursor = here.Next;
            }
        }
        return text;
    }
    public static void Main(string[] args)
    {
        Node end = default(Node);
        Node nodes = new Node(1, new Node(2, end));
        Chain chain = ((Chain)nodes);
        Node second = default(Node);
        {
            Node t5 = nodes.Next;
            bool t6 = (t5 is not null);
            if (t6)
            {
                second = t5;
                second.Item = 99;
            }
        }
        Console.WriteLine(("chain" + Program.Spell(chain)));
    }
}

#nullable enable annotations
namespace Snippet;
public class Node : Standard.IClonable_Of_Snippet_Node
{
    public int Item;
    public Node? Next;
    public Node(int item, Node? next)
    {
        this.Item = item;
        this.Next = next;
    }
    public Node Clone()
    {
        int t1 = this.Item;
        Node t2 = this.Next;
        Node t3;
        if ((t2 is not null))
        {
            t3 = t2.Clone();
        }
        else
        {
            t3 = default(Node);
        }
        return new Node(t1, t3);
    }
}

#nullable enable annotations
namespace Snippet;
public class Chain : Standard.IClonable_Of_Snippet_Chain
{
    public int Item;
    public Chain? Next;
    public Chain(int item, Chain? next)
    {
        this.Item = item;
        this.Next = next;
    }
    public Chain Clone()
    {
        int t1 = this.Item;
        Chain t2 = this.Next;
        Chain t3;
        if ((t2 is not null))
        {
            t3 = t2.Clone();
        }
        else
        {
            t3 = default(Chain);
        }
        return new Chain(t1, t3);
    }
    public static explicit operator Chain(Node value)
    {
        int t1 = value.Item;
        Node t2 = value.Next;
        Chain t3 = default(Chain);
        if ((t2 is not null))
        {
            t3 = ((Chain)t2);
        }
        return new Chain(t1, t3);
    }
    public static explicit operator Node(Chain value)
    {
        int t1 = value.Item;
        Chain t2 = value.Next;
        Node t3 = default(Node);
        if ((t2 is not null))
        {
            t3 = ((Node)t2);
        }
        return new Node(t1, t3);
    }
}
