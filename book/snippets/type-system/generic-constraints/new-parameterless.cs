#nullable enable annotations
using Console = System.Console;
namespace Snippet;
internal class Program
{
    public static void Main(string[] args)
    {
        Creator_Of_Snippet_Box_Of_Snippet_Widget creator = new Creator_Of_Snippet_Box_Of_Snippet_Widget();
        Box_Of_Snippet_Widget box = creator.Create();
        Console.WriteLine(("value=" + MistText.Format(box.Value.Value)));
    }
}

#nullable enable annotations
namespace Snippet;
public class Widget
{
    public int Value;
}

#nullable enable annotations
namespace Snippet;
internal class Creator_Of_Snippet_Box_Of_Snippet_Widget
{
    public Box_Of_Snippet_Widget Create()
    {
        Box_Of_Snippet_Widget t1 = new Box_Of_Snippet_Widget();
        Widget t2 = new Widget();
        t2.Value = 7;
        t1.Value = t2;
        return t1;
    }
}

#nullable enable annotations
namespace Snippet;
public class Box_Of_Snippet_Widget
{
    public Widget Value;
}
