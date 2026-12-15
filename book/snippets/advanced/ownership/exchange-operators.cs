using Standard;

namespace Snippet;

public class Node
{
    public int Value;
    public Node? Next;

    public Node(int value, Node? next)
    {
        this.Value = default(int);
        this.Next = null;
        this.Value = value;
        this.Next = next;
    }
}

public class Stack
{
    private Node? head;

    public void Push(int value)
    {
        Node? rest = MistExchange.Replace<Node?>(null, ref this.head);
        this.head = new Node(value, rest);
    }

    public int? Pop()
    {
        Node? top = MistExchange.Replace<Node?>(null, ref this.head);
        {
            if (top is Node node)
            {
                MistExchange.Swap(ref this.head, ref node.Next);
                return node.Value;
            }
        }
        return null;
    }

    public Stack()
    {
        this.head = null;
    }

    public static Stack __CreateDefault()
    {
        return new Stack();
    }
}

public class Page
{
    public int Number;

    public Page(int number)
    {
        this.Number = default(int);
        this.Number = number;
    }
}

public class Logger
{
    private Page current;
    private int pages;

    public Logger()
    {
        this.pages = default(int);
        this.current = new Page(1);
        this.pages = 1;
    }

    public Page Rotate()
    {
        this.pages = this.pages + 1;
        return MistExchange.Replace<Page>(new Page(this.pages), ref this.current);
    }

    public int Current()
    {
        return this.current.Number;
    }
}

public class Program
{
    public static void Main()
    {
        Stack stack = new Stack();
        stack.Push(1);
        stack.Push(2);
        stack.Push(3);
        System.Console.WriteLine(System.FormattableString.Invariant($"popped {(object?)stack.Pop() ?? "Void"}, then {(object?)stack.Pop() ?? "Void"}"));
        Logger log = new Logger();
        Page finished = log.Rotate();
        System.Console.WriteLine(System.FormattableString.Invariant($"finished page {finished.Number}, writing page {log.Current()}"));
        int[] slots = new int[] { 10, 20 };
        MistExchange.Swap(ref slots[0], ref slots[1]);
        System.Console.WriteLine(System.FormattableString.Invariant($"swapped: {slots[0]}, {slots[1]}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
