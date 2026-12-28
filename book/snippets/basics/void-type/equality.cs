#nullable enable annotations
using Console = System.Console;
public static class __MistEntry
{
    public static int Main(string[] args)
    {
        System.ValueTuple a = default(System.ValueTuple);
        System.ValueTuple b = default(System.ValueTuple);
        Console.WriteLine(("void == void: " + MistText.Format(object.Equals(a, b))));
        Console.WriteLine(("void != void: " + MistText.Format((!object.Equals(a, b)))));
        return 0;
    }
}
