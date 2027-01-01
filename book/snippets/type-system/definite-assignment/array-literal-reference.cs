#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Color[] t1 = new Color[3];
        Color t2 = new Color("red");
        t1[0] = t2;
        Color t3 = new Color("green");
        t1[1] = t3;
        Color t4 = new Color("blue");
        t1[2] = t4;
        Color[] colors = t1;
        Console.WriteLine(colors[0].Name);
        Console.WriteLine(colors[2].Name);
    }
}

#nullable enable annotations
namespace Snippet;
public class Color
{
    public string Name;
    public Color(string name)
    {
        this.Name = name;
    }
}
