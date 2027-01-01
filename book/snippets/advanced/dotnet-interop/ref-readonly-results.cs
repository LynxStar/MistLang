#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        System.Collections.Immutable.ImmutableArray<int>.Builder builder = System.Collections.Immutable.ImmutableArray.CreateBuilder<int>();
        builder.Add(1);
        builder.Add(2);
        System.Collections.Immutable.ImmutableArray<int>.Builder t4 = builder;
        ref readonly int ref3 = ref t4.ItemRef(0);
        ref readonly int first = ref ref3;
        int copied = builder.ItemRef(0);
        builder[0] = 10;
        string t7 = MistText.Format(first);
        string t8 = MistText.Format(copied);
        Console.WriteLine(((("first=" + t7) + ", copied=") + t8));
    }
}
