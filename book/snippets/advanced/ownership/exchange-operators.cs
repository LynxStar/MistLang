using Standard;

namespace Snippet;

public class Node
{
    public int Value;
    public Snippet.Node? Next;

    public Node(int value, Snippet.Node? next)
    {
        this.Value = default(int);
        this.Next = null;
        this.Value = value;
        this.Next = next;
    }
}

public class Stack
{
    private Snippet.Node? head;

    public void Push(int value)
    {
        Snippet.Node? rest = MistExchange.Replace<Snippet.Node?>(null, ref this.head);
        this.head = new Snippet.Node(value, rest);
    }

    public int? Pop()
    {
        Snippet.Node? top = MistExchange.Replace<Snippet.Node?>(null, ref this.head);
        {
            if (top is Snippet.Node node)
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
    private Snippet.Page current;
    private int pages;

    public Logger()
    {
        this.pages = default(int);
        this.current = new Snippet.Page(1);
        this.pages = 1;
    }

    public Snippet.Page Rotate()
    {
        this.pages = this.pages + 1;
        return MistExchange.Replace<Snippet.Page>(new Snippet.Page(this.pages), ref this.current);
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
        Snippet.Stack stack = new Snippet.Stack();
        stack.Push(1);
        stack.Push(2);
        stack.Push(3);
        System.Console.WriteLine(System.FormattableString.Invariant($"popped {(object?)stack.Pop() ?? "Void"}, then {(object?)stack.Pop() ?? "Void"}"));
        Snippet.Logger log = new Snippet.Logger();
        Snippet.Page finished = log.Rotate();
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
