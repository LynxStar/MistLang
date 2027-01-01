#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class AutoCloneDemo
{
    public static void Main()
    {
        Badge shared = new Badge("sans", 10);
        Badge mine = shared.Clone();
        shared.Size = 11;
        string t4 = MistText.Format(shared.Size);
        string t6 = MistText.Format(mine.Size);
        Console.WriteLine(((("shared=" + t4) + ", mine=") + t6));
        Heading original = new Heading("Intro", 12);
        Heading copy = original.Clone();
        copy.Resize(20);
        string t13 = original.Describe();
        string t15 = copy.Describe();
        Console.WriteLine(((("original=" + t13) + ", copy=") + t15));
    }
}

#nullable enable annotations
namespace Snippet;
public class Badge
{
    public string Font;
    public int Size;
    public Badge(string font, int size)
    {
        this.Font = font;
        this.Size = size;
    }
    public virtual Badge Clone()
    {
        return ((Badge)this.MemberwiseClone());
    }
}

#nullable enable annotations
namespace Snippet;
public class Style
{
    public string Font;
    public int Size;
    public Style(string font, int size)
    {
        this.Font = font;
        this.Size = size;
    }
    public virtual Style Clone()
    {
        return ((Style)this.MemberwiseClone());
    }
}

#nullable enable annotations
namespace Snippet;
public class Heading
{
    public string Text;
    public Style Look;
    public Heading(string text, int size)
    {
        this.Text = text;
        Style t2 = new Style("serif", size);
        this.Look = t2;
    }
    public void Resize(int size)
    {
        this.Look.Size = size;
    }
    public string Describe()
    {
        string t1 = this.Text;
        string t4 = MistText.Format(this.Look.Size);
        return ((t1 + " at ") + t4);
    }
    public virtual Heading Clone()
    {
        return new Heading(default(System.ValueTuple), this.Text, this.Look.Clone());
    }
    internal Heading(System.ValueTuple arg0, string arg1, Style arg2)
    {
        this.Text = arg1;
        this.Look = arg2;
    }
}
