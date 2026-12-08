using Standard;

namespace Snippet;

public class Tag : Standard.IClonable<Snippet.Tag>
{
    public int Code;

    public Tag(int code)
    {
        this.Code = default(int);
        this.Code = code;
    }

    public Snippet.Tag Clone()
    {
        return new Snippet.Tag(this.Code);
    }

    public string Describe()
    {
        return System.FormattableString.Invariant($"Tag({this.Code})");
    }
}

public class Note : Standard.IClonable<Snippet.Note>
{
    public string Text;

    public Note(string text)
    {
        this.Text = "";
        this.Text = text;
    }

    public Snippet.Note Clone()
    {
        return new Snippet.Note(this.Text);
    }
}

public class IClonableDemo
{
    public static Snippet.Tag Keep(Snippet.Tag lent)
    {
        Snippet.Tag fresh = lent.Clone();
        fresh.Code = fresh.Code + 1;
        return fresh;
    }

    public static void Main()
    {
        Snippet.Tag original = new Snippet.Tag(7);
        Snippet.Tag kept = Keep(original);
        System.Console.WriteLine($"source={original.Describe()}, owned clone={kept.Describe()}");
        Snippet.Note note = new Snippet.Note("draft");
        Snippet.Note copy = note.Clone();
        copy.Text = "final";
        System.Console.WriteLine($"note={note.Text}, copy={copy.Text}");
    }

    public IClonableDemo()
    {
    }

    public static IClonableDemo __CreateDefault()
    {
        return new IClonableDemo();
    }
}
