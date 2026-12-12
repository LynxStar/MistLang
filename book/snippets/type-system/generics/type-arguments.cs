using global::Standard;

namespace Snippet;

public class Program
{
    public static void Main(string[] args)
    {
        global::Snippet.GenericBox<int> box = new global::Snippet.GenericBox<int>(42);
        global::System.Console.WriteLine(box.GetItem().ToString(global::System.Globalization.CultureInfo.InvariantCulture));
        string result = global::Snippet.Utilities.Identity<string>("hello");
        global::System.Console.WriteLine(result);
        global::Snippet.IGenericContainer<int> container = new global::Snippet.GenericBox<int>(99);
        global::System.Console.WriteLine(container.GetItem().ToString(global::System.Globalization.CultureInfo.InvariantCulture));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
