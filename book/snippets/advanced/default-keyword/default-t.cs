#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        int i = default(int);
        bool b = default(bool);
        string s = "";
        string t1 = MistText.Format(i);
        string t2 = MistText.Format(b);
        string t3 = s;
        Console.WriteLine(((((("int=" + t1) + " bool=") + t2) + " string=") + t3));
    }
}
