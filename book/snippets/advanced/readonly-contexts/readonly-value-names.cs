#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static int Count(Box box)
    {
        return box.Items;
    }
    public static Box Fuller(Box first, Box second)
    {
        if ((first.Items >= second.Items))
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
        Box fuller = Program.Fuller(inner, new Box());
        Label label = new Label(inner);
        int total = (Program.Count(label.Of) + fuller.Items);
        inner = new Box();
        Program.Wipe(inner);
        return total;
    }
    public static void Main(string[] args)
    {
        Shelf shelf = new Shelf();
        string t3 = MistText.Format(Program.Report(shelf));
        string t6 = MistText.Format(shelf.Inner.Items);
        Console.WriteLine(((("report=" + t3) + ", items=") + t6));
    }
}

#nullable enable annotations
namespace Snippet;
public class Box
{
    public int Items = Box.Initialize_Items();
    public void Clear()
    {
        this.Items = 0;
    }
    internal static int Initialize_Items()
    {
        return 3;
    }
}

#nullable enable annotations
namespace Snippet;
public class Shelf
{
    public Box Inner = Shelf.Initialize_Inner();
    internal static Box Initialize_Inner()
    {
        return new Box();
    }
}

#nullable enable annotations
namespace Snippet;
public class Label
{
    public Box Of;
    public Label(Box box)
    {
        this.Of = box;
    }
}
