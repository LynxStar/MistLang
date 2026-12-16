using Standard;

namespace Snippet;

public class Badge : IClonable<Badge>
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

    public Badge Clone()
    {
        var copy = (Badge)MemberwiseClone();
        return copy;
    }
}

public class Style : IClonable<Style>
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

    public Style Clone()
    {
        var copy = (Style)MemberwiseClone();
        return copy;
    }
}

public class Heading : IClonable<Heading>
{
    public string Text;
    public Style Look;

    public Heading(string text, int size)
    {
        this.Text = "";
        this.Text = text;
        this.Look = new Style("serif", size);
    }

    public void Resize(int size)
    {
        this.Look.Size = size;
    }

    public string Describe()
    {
        return System.FormattableString.Invariant($"{this.Text} at {this.Look.Size}");
    }

    public Heading Clone()
    {
        var copy = (Heading)MemberwiseClone();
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
        Badge shared = new Badge("sans", 10);
        Badge mine = shared.Clone();
        shared.Size = 11;
        System.Console.WriteLine(System.FormattableString.Invariant($"shared={shared.Size}, mine={mine.Size}"));
        Heading original = new Heading("Intro", 12);
        Heading copy = original.Clone();
        copy.Resize(20);
        System.Console.WriteLine($"original={original.Describe()}, copy={copy.Describe()}");
    }

    public AutoCloneDemo()
    {
    }

    public static AutoCloneDemo __CreateDefault()
    {
        return new AutoCloneDemo();
    }
}
