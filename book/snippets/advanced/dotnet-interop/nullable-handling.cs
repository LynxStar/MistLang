using global::Standard;
using global::System.Collections.Generic;

namespace DotnetInteropSnippets;

public class Program
{
    public static void Main()
    {
        global::System.Collections.Generic.Dictionary<string, int> dict = new global::System.Collections.Generic.Dictionary<string, int>();
        dict.Add("answer", 42);
        if (dict.ContainsKey("answer"))
        {
            int value = dict["answer"];
            global::System.Console.WriteLine(global::System.FormattableString.Invariant($"Found={value}"));
        }
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
