using global::Standard;

namespace Snippet;

public class Node
{
    public int Value;
    public global::Snippet.Node? Next;

    public Node(int value, global::Snippet.Node? next)
    {
        this.Value = default(int);
        this.Next = null;
        this.Value = value;
        this.Next = next;
    }
}

public class Stack
{
    private global::Snippet.Node? head;

    public void Push(int value)
    {
        global::Snippet.Node? rest = global::MistExchange.Replace<global::Snippet.Node?>(null, ref this.head);
        this.head = new global::Snippet.Node(value, rest);
    }

    public int? Pop()
    {
        global::Snippet.Node? top = global::MistExchange.Replace<global::Snippet.Node?>(null, ref this.head);
        {
            if (top is global::Snippet.Node node)
            {
                global::MistExchange.Swap(ref this.head, ref node.Next);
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
    private global::Snippet.Page current;
    private int pages;

    public Logger()
    {
        this.pages = default(int);
        this.current = new global::Snippet.Page(1);
        this.pages = 1;
    }

    public global::Snippet.Page Rotate()
    {
        this.pages = this.pages + 1;
        return global::MistExchange.Replace<global::Snippet.Page>(new global::Snippet.Page(this.pages), ref this.current);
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
        global::Snippet.Stack stack = new global::Snippet.Stack();
        stack.Push(1);
        stack.Push(2);
        stack.Push(3);
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"popped {(object?)stack.Pop() ?? "Void"}, then {(object?)stack.Pop() ?? "Void"}"));
        global::Snippet.Logger log = new global::Snippet.Logger();
        global::Snippet.Page finished = log.Rotate();
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"finished page {finished.Number}, writing page {log.Current()}"));
        int[] slots = new int[] { 10, 20 };
        global::MistExchange.Swap(ref slots[0], ref slots[1]);
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"swapped: {slots[0]}, {slots[1]}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
