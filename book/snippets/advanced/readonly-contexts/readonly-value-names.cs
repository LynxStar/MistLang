using Standard;

namespace Snippet;

public class Box
{
    public int Items = 3;

    public void Clear()
    {
        this.Items = 0;
    }

    public Box()
    {
    }

    public static Box __CreateDefault()
    {
        return new Box();
    }
}

public class Shelf
{
    public Box Inner = new Box();

    public Shelf()
    {
    }

    public static Shelf __CreateDefault()
    {
        return new Shelf();
    }
}

public class Label
{
    public Box Of;

    public Label(Box box)
    {
        this.Of = Box.__CreateDefault();
        this.Of = box;
    }
}

public class Program
{
    public static int Count(Box box)
    {
        return box.Items;
    }

    public static Box Fuller(Box first, Box second)
    {
        if (first.Items >= second.Items)
        {
            return first;
        }
        return second;
    }

    public static void Wipe(Box box)
    {
        box.Clear();
    }

    public static int Report(Shelf shelf)
    {
        Box inner = shelf.Inner;
        Box fuller = Fuller(inner, new Box());
        Label label = new Label(inner);
        int total = Count(label.Of) + fuller.Items;
        inner = new Box();
        Wipe(inner);
        return total;
    }

    public static void Main(string[] args)
    {
        Shelf shelf = new Shelf();
        System.Console.WriteLine(System.FormattableString.Invariant($"report={Report(shelf)}, items={shelf.Inner.Items}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
