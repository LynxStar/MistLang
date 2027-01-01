#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Tiger tiger = new Tiger(10);
        Jaguar first = ((Jaguar)tiger);
        Jaguar second = ((Jaguar)tiger);
        Tiger back = ((Tiger)second);
        Jaguar kept = ((Jaguar)tiger);
        Console.WriteLine(("first " + first.Describe()));
        Console.WriteLine(("second " + second.Describe()));
        Console.WriteLine(("back " + back.Describe()));
        Console.WriteLine(("kept " + kept.Describe()));
    }
}

#nullable enable annotations
namespace Snippet;
public class Tiger : Standard.IClonable_Of_Snippet_Tiger
{
    internal static int made = Snippet.Tiger.Initialize_made();
    internal int stripes;
    public Tiger(int stripes)
    {
        this.stripes = stripes;
    }
    public Tiger Clone()
    {
        Snippet.Tiger.made = (Snippet.Tiger.made + 1);
        return new Tiger((this.stripes + Snippet.Tiger.made));
    }
    public string Describe()
    {
        string t2 = MistText.Format(this.stripes);
        string t4 = MistText.Format(Snippet.Tiger.made);
        return ((("stripes=" + t2) + " made=") + t4);
    }
    internal static int Initialize_made()
    {
        return 0;
    }
}

#nullable enable annotations
namespace Snippet;
internal class Jaguar : Standard.IClonable_Of_Snippet_Jaguar
{
    internal static int made = Snippet.Jaguar.Initialize_made();
    internal int stripes;
    public Jaguar(int stripes)
    {
        this.stripes = stripes;
    }
    public Jaguar Clone()
    {
        Snippet.Jaguar.made = (Snippet.Jaguar.made + 1);
        return new Jaguar((this.stripes + Snippet.Jaguar.made));
    }
    public string Describe()
    {
        string t2 = MistText.Format(this.stripes);
        string t4 = MistText.Format(Snippet.Jaguar.made);
        return ((("stripes=" + t2) + " made=") + t4);
    }
    internal static int Initialize_made()
    {
        return 0;
    }
    public static explicit operator Jaguar(Tiger value)
    {
        Snippet.Jaguar.made = (Snippet.Jaguar.made + 1);
        return new Jaguar((value.stripes + Snippet.Jaguar.made));
    }
    public static explicit operator Tiger(Jaguar value)
    {
        Tiger.made = (Tiger.made + 1);
        return new Tiger((value.stripes + Tiger.made));
    }
}
