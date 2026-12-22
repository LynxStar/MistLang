using Standard;

namespace Snippet;

public interface ITaggable
{
    string Tag();

    string DisplayTag()
    {
        return $"[{this.Tag()}]";
    }
}

public class Widget : ITaggable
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

    string ITaggable.Tag() => this.GetWidgetTag();

    protected string __conformanceλ536e69707065742e576964676574_0_0() => this.GetWidgetTag();
}

public class Program
{
    public static void Main(string[] args)
    {
        Widget widget = new Widget();
        ITaggable taggable = widget;
        System.Console.WriteLine(taggable.Tag());
        System.Console.WriteLine(taggable.DisplayTag());
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
