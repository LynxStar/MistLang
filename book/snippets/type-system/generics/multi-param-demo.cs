using global::Standard;

namespace Snippet;

public class MultiParamDemo
{
    public static void Run()
    {
        global::Snippet.KeyValueStore<string, int> store = new global::Snippet.KeyValueStore<string, int>("age", 30);
        global::System.Console.WriteLine(store.Describe());
        global::Snippet.KeyValueStore<int, bool> mixed = new global::Snippet.KeyValueStore<int, bool>(1, true);
        global::System.Console.WriteLine(mixed.Describe());
    }

    public MultiParamDemo()
    {
    }

    public static MultiParamDemo __CreateDefault()
    {
        return new MultiParamDemo();
    }
}
