using global::Standard;

namespace Snippet;

public class Pick__P2__Standard_String__Standard_Int32
{
    public int? Second;

    public string Show()
    {
        {
            if (this.Second is int kept)
            {
                return global::System.FormattableString.Invariant($"kept {kept}");
            }
        }
        return "none";
    }

    public Pick__P2__Standard_String__Standard_Int32()
    {
        this.Second = null;
    }

    public static Pick__P2__Standard_String__Standard_Int32 __CreateDefault()
    {
        return new Pick__P2__Standard_String__Standard_Int32();
    }
}

public class Pick__P2__Standard_Int32__Standard_String
{
    public string? Second;

    public string Show()
    {
        {
            if (this.Second is string kept)
            {
                return $"kept {kept}";
            }
        }
        return "none";
    }

    public Pick__P2__Standard_Int32__Standard_String()
    {
        this.Second = null;
    }

    public static Pick__P2__Standard_Int32__Standard_String __CreateDefault()
    {
        return new Pick__P2__Standard_Int32__Standard_String();
    }
}

public class Program
{
    public static void Main(string[] cmdArgs)
    {
        global::Snippet.Pick__P2__Standard_String__Standard_Int32 numbers = new global::Snippet.Pick__P2__Standard_String__Standard_Int32();
        global::Snippet.Pick__P2__Standard_Int32__Standard_String words = new global::Snippet.Pick__P2__Standard_Int32__Standard_String();
        words.Second = "b";
        global::System.Console.WriteLine($"{numbers.Show()} {words.Show()}");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
