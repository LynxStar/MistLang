#nullable enable annotations
using Console = System.Console;
namespace DotnetInteropSnippets;
public class Program
{
    public static void Main()
    {
        System.Collections.Generic.Dictionary<string, int> dict = new System.Collections.Generic.Dictionary<string, int>();
        dict.Add("answer", 42);
        if (dict.ContainsKey("answer"))
        {
            int value = dict["answer"];
            Console.WriteLine(("Found=" + MistText.Format(value)));
        }
    }
}
