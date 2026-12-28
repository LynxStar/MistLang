#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes("Hello");
        Console.WriteLine(("length=" + MistText.Format(bytes.Length)));
        string text = System.Text.Encoding.UTF8.GetString(bytes);
        Console.WriteLine(("text=" + text));
    }
}
