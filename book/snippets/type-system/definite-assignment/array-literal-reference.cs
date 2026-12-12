using global::Standard;

namespace Snippet;

public class Color
{
    public string Name;

    public Color(string name)
    {
        this.Name = "";
        this.Name = name;
    }
}

public class Program
{
    public static void Main(string[] args)
    {
        global::Snippet.Color[] colors = new global::Snippet.Color[] { new global::Snippet.Color("red"), new global::Snippet.Color("green"), new global::Snippet.Color("blue") };
        global::System.Console.WriteLine(colors[0].Name);
        global::System.Console.WriteLine(colors[2].Name);
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
