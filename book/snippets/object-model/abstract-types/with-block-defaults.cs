using global::Standard;

namespace Snippet;

public interface ITaggable
{
    string Tag();

    string DisplayTag()
    {
        return $"[{this.Tag()}]";
    }
}

public class Widget : global::Snippet.ITaggable
{
    public string GetWidgetTag()
    {
        return "widget";
    }

    public Widget()
    {
    }

    public static Widget __CreateDefault()
    {
        return new Widget();
    }

    string global::Snippet.ITaggable.Tag() => this.GetWidgetTag();

    protected string __conformanceλ536e69707065742e576964676574_0_0() => this.GetWidgetTag();
}

public class Program
{
    public static void Main(string[] args)
    {
        global::Snippet.Widget widget = new global::Snippet.Widget();
        global::Snippet.ITaggable taggable = widget;
        global::System.Console.WriteLine(taggable.Tag());
        global::System.Console.WriteLine(taggable.DisplayTag());
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
