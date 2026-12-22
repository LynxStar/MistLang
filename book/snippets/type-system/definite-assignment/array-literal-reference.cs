using Standard;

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
        Color[] colors = new Color[] { new Color("red"), new Color("green"), new Color("blue") };
        System.Console.WriteLine(colors[0].Name);
        System.Console.WriteLine(colors[2].Name);
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
