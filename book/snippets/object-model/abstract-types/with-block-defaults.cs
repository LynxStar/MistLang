#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Widget widget = new Widget();
        ITaggable taggable = ((ITaggable)widget);
        Console.WriteLine(taggable.Tag());
        Console.WriteLine(taggable.DisplayTag());
    }
}

#nullable enable annotations
namespace Snippet;
public interface ITaggable
{
    public string Tag();
    public string DisplayTag();
}

#nullable enable annotations
namespace Snippet;
public class Widget : ITaggable
{
    public string DisplayTag()
    {
        return (("[" + this.GetWidgetTag()) + "]");
    }
    public string GetWidgetTag()
    {
        return "widget";
    }
    string ITaggable.Tag()
    {
        return this.GetWidgetTag();
    }
}
