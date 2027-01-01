#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static string Describe(object value)
    {
        return ("object " + MistText.Format(value));
    }
    public static void Main(string[] args)
    {
        Console.WriteLine(System.Text.Json.JsonSerializer.Serialize<int>(3));
        Console.WriteLine(System.Text.Json.JsonSerializer.Serialize<int>(4, new System.Text.Json.JsonSerializerOptions()));
        System.Text.StringBuilder builder = new System.Text.StringBuilder();
        builder.AppendJoin("-", "a", "b", "c");
        System.Text.StringBuilder t5 = builder;
        object t6 = ((object)1);
        object t7 = ((object)2);
        t5.AppendFormat(" {0}+{1}", t6, t7);
        Console.WriteLine(MistText.Format(((object)MistText.Format(builder))));
        object boxed = ((object)7);
        Console.WriteLine(Program.Describe(boxed));
        Console.WriteLine(Program.Describe(((object)new System.ValueTuple<int, string>(1, "one"))));
    }
}
