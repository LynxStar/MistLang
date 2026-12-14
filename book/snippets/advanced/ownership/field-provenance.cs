using global::Standard;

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
        return global::System.FormattableString.Invariant($"Node({this.Id})");
    }
}

public class Slot
{
    public global::Snippet.Node Current;
    public int Count;

    public Slot(global::Snippet.Node first)
    {
        this.Count = default(int);
        this.Current = first;
        this.Count = 1;
    }

    public string Describe()
    {
        return global::System.FormattableString.Invariant($"Slot(Current={this.Current.Describe()}, Count={this.Count})");
    }
}

public class FieldProvenanceDemo
{
    public static void Main()
    {
        global::Snippet.Slot s = new global::Snippet.Slot(new global::Snippet.Node(1));
        s.Current = new global::Snippet.Node(2);
        s.Count = 2;
        global::Snippet.Node spare = new global::Snippet.Node(3);
        s.Current = spare;
        global::System.Console.WriteLine($"provenance={s.Describe()}");
    }

    public FieldProvenanceDemo()
    {
    }

    public static FieldProvenanceDemo __CreateDefault()
    {
        return new FieldProvenanceDemo();
    }
}
