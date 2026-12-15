using Standard;

namespace Snippet;

public class Node
{
    public int Id;

    public Node(int id)
    {
        this.Id = default(int);
        this.Id = id;
    }

    public string Describe()
    {
        return System.FormattableString.Invariant($"Node({this.Id})");
    }
}

public class Slot
{
    public Node Current;
    public int Count;

    public Slot(Node first)
    {
        this.Count = default(int);
        this.Current = first;
        this.Count = 1;
    }

    public string Describe()
    {
        return System.FormattableString.Invariant($"Slot(Current={this.Current.Describe()}, Count={this.Count})");
    }
}

public class FieldProvenanceDemo
{
    public static void Main()
    {
        Slot s = new Slot(new Node(1));
        s.Current = new Node(2);
        s.Count = 2;
        Node spare = new Node(3);
        s.Current = spare;
        System.Console.WriteLine($"provenance={s.Describe()}");
    }

    public FieldProvenanceDemo()
    {
    }

    public static FieldProvenanceDemo __CreateDefault()
    {
        return new FieldProvenanceDemo();
    }
}
