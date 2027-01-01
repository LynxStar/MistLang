#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class IClonableDemo
{
    public static Tag Keep(Tag lent)
    {
        Tag fresh = lent.Clone();
        fresh.Code = (fresh.Code + 1);
        return fresh;
    }
    public static void Main()
    {
        Tag original = new Tag(7);
        Tag kept = IClonableDemo.Keep(original);
        string t3 = original.Describe();
        string t5 = kept.Describe();
        Console.WriteLine(((("source=" + t3) + ", owned clone=") + t5));
        Note note = new Note("draft");
        Note copy = note.Clone();
        copy.Text = "final";
        string t11 = note.Text;
        string t12 = copy.Text;
        Console.WriteLine(((("note=" + t11) + ", copy=") + t12));
    }
}

#nullable enable annotations
namespace Snippet;
public class Tag : Standard.IClonable_Of_Snippet_Tag
{
    public int Code;
    public Tag(int code)
    {
        this.Code = code;
    }
    public Tag Clone()
    {
        return new Tag(this.Code);
    }
    public string Describe()
    {
        return (("Tag(" + MistText.Format(this.Code)) + ")");
    }
}

#nullable enable annotations
namespace Snippet;
public class Note : Standard.IClonable_Of_Snippet_Note
{
    public string Text;
    public Note(string text)
    {
        this.Text = text;
    }
    public Note Clone()
    {
        return new Note(this.Text);
    }
}
