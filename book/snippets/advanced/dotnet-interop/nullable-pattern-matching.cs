#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        System.Collections.Generic.Dictionary<string, int> dict = new System.Collections.Generic.Dictionary<string, int>();
        dict.Add("hello", 42);
        if (dict.ContainsKey("hello"))
        {
            int value = dict["hello"];
            Console.WriteLine(("Found=" + MistText.Format(value)));
        }
        string name = "Mist";
        string s = default(string);
        {
            string t7 = name;
            bool t8 = (t7 is not null);
            if (t8)
            {
                s = t7;
                Console.WriteLine(("Name=" + s));
            }
        }
        string empty = default(string);
        string e = default(string);
        {
            string t12 = empty;
            bool t13 = (t12 is not null);
            if (t13)
            {
                e = t12;
                Console.WriteLine(("Unreachable=" + e));
            }
            else
            {
                Console.WriteLine("Value=void");
            }
        }
    }
}
