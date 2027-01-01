#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class MultiParamDemo
{
    public static void Run()
    {
        KeyValueStore_Of_String_And_Int32 store = new KeyValueStore_Of_String_And_Int32("age", 30);
        Console.WriteLine(store.Describe());
        KeyValueStore_Of_Int32_And_Boolean mixed = new KeyValueStore_Of_Int32_And_Boolean(1, true);
        Console.WriteLine(mixed.Describe());
    }
}
