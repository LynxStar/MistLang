using global::Standard;
using global::System.Text;
using global::System.Text.Json;

namespace Snippet;

public class Program
{
    public static string Describe(global::System.Object value)
    {
        return $"object {(global::MistInvariant.Text(value))}";
    }

    public static void Main(string[] args)
    {
        global::System.Console.WriteLine(global::System.Text.Json.JsonSerializer.Serialize<int>(3));
        global::System.Console.WriteLine(global::System.Text.Json.JsonSerializer.Serialize<int>(4, new global::System.Text.Json.JsonSerializerOptions()));
        global::System.Text.StringBuilder builder = new global::System.Text.StringBuilder();
        builder.AppendJoin("-", "a", "b", "c");
        builder.AppendFormat(" {0}+{1}", 1, 2);
        global::System.Console.WriteLine(global::MistInvariant.Text(builder));
        global::System.Object boxed = 7;
        global::System.Console.WriteLine(Describe(boxed));
        global::System.Console.WriteLine(Describe((1, "one")));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
