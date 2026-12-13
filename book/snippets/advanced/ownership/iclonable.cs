using global::Standard;

namespace Snippet;

public class Tag : global::Standard.IClonable<global::Snippet.Tag>
{
    public int Code;

    public Tag(int code)
    {
        this.Code = default(int);
        this.Code = code;
    }

    public global::Snippet.Tag Clone()
    {
        return new global::Snippet.Tag(this.Code);
    }

    public string Describe()
    {
        return global::System.FormattableString.Invariant($"Tag({this.Code})");
    }
}

public class Note : global::Standard.IClonable<global::Snippet.Note>
{
    public string Text;

    public Note(string text)
    {
        this.Text = "";
        this.Text = text;
    }

    public global::Snippet.Note Clone()
    {
        return new global::Snippet.Note(this.Text);
    }
}

public class IClonableDemo
{
    public static global::Snippet.Tag Keep(global::Snippet.Tag lent)
    {
        global::Snippet.Tag fresh = lent.Clone();
        fresh.Code = fresh.Code + 1;
        return fresh;
    }

    public static void Main()
    {
        global::Snippet.Tag original = new global::Snippet.Tag(7);
        global::Snippet.Tag kept = Keep(original);
        global::System.Console.WriteLine($"source={original.Describe()}, owned clone={kept.Describe()}");
        global::Snippet.Note note = new global::Snippet.Note("draft");
        global::Snippet.Note copy = note.Clone();
        copy.Text = "final";
        global::System.Console.WriteLine($"note={note.Text}, copy={copy.Text}");
    }

    public IClonableDemo()
    {
    }

    public static IClonableDemo __CreateDefault()
    {
        return new IClonableDemo();
    }
}
