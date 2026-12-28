#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main()
    {
        Stack stack = new Stack();
        stack.Push(1);
        stack.Push(2);
        stack.Push(3);
        System.Nullable<int> t5 = stack.Pop();
        string t6 = (t5.HasValue ? MistText.Format(t5.Value) : "Void");
        System.Nullable<int> t11 = stack.Pop();
        string t12 = (t11.HasValue ? MistText.Format(t11.Value) : "Void");
        Console.WriteLine(((("popped " + t6) + ", then ") + t12));
        Logger log = new Logger();
        Page finished = log.Rotate();
        string t21 = MistText.Format(finished.Number);
        string t24 = MistText.Format(log.Current());
        Console.WriteLine(((("finished page " + t21) + ", writing page ") + t24));
        int[] t28 = new int[2];
        t28[0] = 10;
        t28[1] = 20;
        int[] slots = t28;
        int[] t29 = slots;
        int[] t30 = slots;
        int t31 = t29[0];
        int t32 = t30[1];
        t29[0] = t32;
        t30[1] = t31;
        string t35 = MistText.Format(slots[0]);
        string t38 = MistText.Format(slots[1]);
        Console.WriteLine(((("swapped: " + t35) + ", ") + t38));
    }
}

#nullable enable annotations
namespace Snippet;
public class Node
{
    public int Value;
    public Node? Next;
    public Node(int value, Node? next)
    {
        this.Value = value;
        this.Next = next;
    }
}

#nullable enable annotations
namespace Snippet;
public class Stack
{
    private Node? head;
    public void Push(int value)
    {
        Node t1 = default(Node);
        Node t2 = this.head;
        this.head = t1;
        Node rest = t2;
        Node t6 = new Node(value, rest);
        this.head = t6;
    }
    public System.Nullable<int> Pop()
    {
        Node t1 = default(Node);
        Node t2 = this.head;
        this.head = t1;
        Node top = t2;
        Node node = default(Node);
        {
            Node t3 = top;
            bool t4 = (t3 is not null);
            if (t4)
            {
                node = t3;
                Node t6 = node;
                Node t7 = this.head;
                Node t8 = t6.Next;
                this.head = t8;
                t6.Next = t7;
                return new System.Nullable<int>(node.Value);
            }
        }
        return default(System.Nullable<int>);
    }
}

#nullable enable annotations
namespace Snippet;
public class Page
{
    public int Number;
    public Page(int number)
    {
        this.Number = number;
    }
}

#nullable enable annotations
namespace Snippet;
public class Logger
{
    private Page current;
    private int pages;
    public Logger()
    {
        Page t1 = new Page(1);
        this.current = t1;
        this.pages = 1;
    }
    public Page Rotate()
    {
        int t2 = (this.pages + 1);
        this.pages = t2;
        Page t4 = new Page(this.pages);
        Page t5 = this.current;
        this.current = t4;
        return t5;
    }
    public int Current()
    {
        return this.current.Number;
    }
}
