using global::Standard;

namespace Snippet;

public class Badge : global::Standard.IClonable<global::Snippet.Badge>
{
    public string Font;
    public int Size;

    public Badge(string font, int size)
    {
        this.Font = "";
        this.Size = default(int);
        this.Font = font;
        this.Size = size;
    }

    public global::Snippet.Badge Clone()
    {
        var copy = (global::Snippet.Badge)MemberwiseClone();
        return copy;
    }
}

public class Style : global::Standard.IClonable<global::Snippet.Style>
{
    public string Font;
    public int Size;

    public Style(string font, int size)
    {
        this.Font = "";
        this.Size = default(int);
        this.Font = font;
        this.Size = size;
    }

    public global::Snippet.Style Clone()
    {
        var copy = (global::Snippet.Style)MemberwiseClone();
        return copy;
    }
}

public class Heading : global::Standard.IClonable<global::Snippet.Heading>
{
    public string Text;
    public global::Snippet.Style Look;

    public Heading(string text, int size)
    {
        this.Text = "";
        this.Text = text;
        this.Look = new global::Snippet.Style("serif", size);
    }

    public void Resize(int size)
    {
        this.Look.Size = size;
    }

    public string Describe()
    {
        return global::System.FormattableString.Invariant($"{this.Text} at {this.Look.Size}");
    }

    public global::Snippet.Heading Clone()
    {
        var copy = (global::Snippet.Heading)MemberwiseClone();
        copy.__CloneSlots_Heading();
        return copy;
    }

    protected void __CloneSlots_Heading()
    {
        this.Look = this.Look?.Clone()!;
    }
}

public class AutoCloneDemo
{
    public static void Main()
    {
        global::Snippet.Badge shared = new global::Snippet.Badge("sans", 10);
        global::Snippet.Badge mine = shared.Clone();
        shared.Size = 11;
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"shared={shared.Size}, mine={mine.Size}"));
        global::Snippet.Heading original = new global::Snippet.Heading("Intro", 12);
        global::Snippet.Heading copy = original.Clone();
        copy.Resize(20);
        global::System.Console.WriteLine($"original={original.Describe()}, copy={copy.Describe()}");
    }

    public AutoCloneDemo()
    {
    }

    public static AutoCloneDemo __CreateDefault()
    {
        return new AutoCloneDemo();
    }
}
