#nullable enable annotations
using Console = System.Console;
public static class __MistEntry
{
    public static int Main(string[] args)
    {
        MyApp.Helper helper = new MyApp.Helper("world");
        Console.WriteLine(helper.Greet());
        return 0;
    }
}

#nullable enable annotations
namespace MyApp;
public class Helper
{
    private string target;
    public Helper(string target)
    {
        this.target = target;
    }
    public string Greet()
    {
        return (("Hello, " + this.target) + "!");
    }
}
