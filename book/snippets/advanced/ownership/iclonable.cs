using Standard;

namespace Snippet;

public class Tag : IClonable<Tag>
{
    public int Code;

    public Tag(int code)
    {
        this.Code = default(int);
        this.Code = code;
    }

    public Tag Clone()
    {
        return new Tag(this.Code);
    }

    public string Describe()
    {
        return System.FormattableString.Invariant($"Tag({this.Code})");
    }
}

public class Note : IClonable<Note>
{
    public string Text;

    public Note(string text)
    {
        this.Text = "";
        this.Text = text;
    }

    public Note Clone()
    {
        return new Note(this.Text);
    }
}

public class IClonableDemo
{
    public static Tag Keep(Tag lent)
    {
        Tag fresh = lent.Clone();
        fresh.Code = fresh.Code + 1;
        return fresh;
    }

    public static void Main()
    {
        Tag original = new Tag(7);
        Tag kept = Keep(original);
        System.Console.WriteLine($"source={original.Describe()}, owned clone={kept.Describe()}");
        Note note = new Note("draft");
        Note copy = note.Clone();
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
