#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class FieldProvenanceDemo
{
    public static void Main()
    {
        Slot s = new Slot(new Node(1));
        s.Current = new Node(2);
        s.Count = 2;
        Node spare = new Node(3);
        s.Current = spare;
        Console.WriteLine(("provenance=" + s.Describe()));
    }
}

#nullable enable annotations
namespace Snippet;
public class Node
{
    public int Id;
    public Node(int id)
    {
        this.Id = id;
    }
    public string Describe()
    {
        return (("Node(" + MistText.Format(this.Id)) + ")");
    }
}

#nullable enable annotations
namespace Snippet;
public class Slot
{
    public Node Current;
    public int Count;
    public Slot(Node first)
    {
        this.Current = first;
        this.Count = 1;
    }
    public string Describe()
    {
        string t2 = this.Current.Describe();
        string t4 = MistText.Format(this.Count);
        return (((("Slot(Current=" + t2) + ", Count=") + t4) + ")");
    }
}
