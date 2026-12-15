using Standard;

namespace Snippet;

public class MultiParamDemo
{
    public static void Run()
    {
        KeyValueStore<string, int> store = new KeyValueStore<string, int>("age", 30);
        System.Console.WriteLine(store.Describe());
        KeyValueStore<int, bool> mixed = new KeyValueStore<int, bool>(1, true);
        System.Console.WriteLine(mixed.Describe());
    }

    public MultiParamDemo()
    {
    }

    public static MultiParamDemo __CreateDefault()
    {
        return new MultiParamDemo();
    }
}
