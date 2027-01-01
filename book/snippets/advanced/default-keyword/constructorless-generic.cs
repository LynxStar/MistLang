#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Box_Of_Snippet_Widget t1 = new Box_Of_Snippet_Widget();
        Widget t2 = new Widget();
        t2.Value = 7;
        t1.Value = t2;
        Box_Of_Snippet_Widget constructed = t1;
        Box_Of_Snippet_Widget t3 = new Box_Of_Snippet_Widget();
        Widget t4 = new Widget();
        t4.Value = 7;
        t3.Value = t4;
        Box_Of_Snippet_Widget defaulted = t3;
        string t7 = MistText.Format(constructed.Value.Value);
        string t10 = MistText.Format(defaulted.Value.Value);
        Console.WriteLine(((("new=" + t7) + " default=") + t10));
        constructed.Value.Value = 9;
        Console.WriteLine(("independent=" + MistText.Format(defaulted.Value.Value)));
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
public class Box_Of_Snippet_Widget
{
    public Widget Value;
}
